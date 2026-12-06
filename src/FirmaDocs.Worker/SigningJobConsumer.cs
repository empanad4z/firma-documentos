using System.Collections.Concurrent;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Application.Persistence;
using FirmaDocs.Infrastructure.Health;
using FirmaDocs.Infrastructure.Tenancy;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FirmaDocs.Worker;

/// <summary>
/// Takes jobs from the Redis queue and runs them, up to Worker:MaxConcurrentJobs at a time (ADR 0005, ADR 0026).
/// Each message runs in its own DI scope with the message's client as the current one (ADR 0008), and is acknowledged
/// once its result is saved.
/// A message that fails stays pending: after 60 s without activity any worker claims it, and with more than three
/// deliveries the job is given up and the document fails, so support can retry it.
/// Public so the integration tests can run it against a real Redis and PostgreSQL.
/// </summary>
public sealed partial class SigningJobConsumer(
    IServiceScopeFactory scopes,
    IJobQueue queue,
    SigningJobConsumerSettings settings,
    HealthCheckService health,
    ILogger<SigningJobConsumer> logger) : BackgroundService
{
    public const int MaxDeliveries = 3;
    private const int MaxConflictRetries = 3;

    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan ClaimInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ClaimMinIdle = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);
    private static readonly long DatabaseCheckValidityMs = 5_000;

    // The container's host name: unique per replica and stable across restarts of the same container.
    private readonly string consumer = Environment.MachineName;
    private readonly SemaphoreSlim slots = new(settings.MaxConcurrentJobs, settings.MaxConcurrentJobs);
    private readonly ConcurrentDictionary<string, Task> inFlight = new();

    // Cancelled only when the host's shutdown timeout runs out; until then, jobs in progress finish.
    private readonly CancellationTokenSource processingCancellation = new();

    private long databaseCheckedUntilMs;
    private bool databaseDown;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await EnsureQueueAsync(stoppingToken);

        // Claim on start too: a restarted container finds the messages it held before.
        var nextClaimMs = 0L;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Wait for a free slot, without taking it yet.
                await slots.WaitAsync(stoppingToken);
                slots.Release();

                // While PostgreSQL is down, reading or claiming would only spend delivery counts (ADR 0005).
                if (!await IsDatabaseAvailableAsync(stoppingToken))
                {
                    await Task.Delay(RetryDelay, stoppingToken);
                    continue;
                }

                var jobs = new List<QueuedJob>();
                if (Environment.TickCount64 >= nextClaimMs)
                {
                    nextClaimMs = Environment.TickCount64 + (long)ClaimInterval.TotalMilliseconds;
                    var claimed = await queue.ClaimIdleAsync(consumer, ClaimMinIdle, slots.CurrentCount, stoppingToken);
                    jobs.AddRange(claimed.Where(job => !inFlight.ContainsKey(job.EntryId)));
                }

                if (slots.CurrentCount > jobs.Count)
                {
                    jobs.AddRange(await queue.ReadAsync(consumer, slots.CurrentCount - jobs.Count, stoppingToken));
                }

                foreach (var job in jobs)
                {
                    Start(job);
                }

                if (jobs.Count == 0)
                {
                    await Task.Delay(PollInterval, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                LogQueueFailed(logger, exception);
                await DelayIgnoringStop(RetryDelay, stoppingToken);
            }
        }

        // Stopping: no new messages; let the ones in progress finish (stop_grace_period in docker-compose.yml).
        LogStopping(logger, inFlight.Count);
        await Task.WhenAll(inFlight.Values);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        // The token fires when the host's shutdown timeout runs out: the jobs still running are cancelled, and their
        // messages stay pending for another worker.
        await using var registration = cancellationToken.Register(processingCancellation.Cancel);
        await base.StopAsync(cancellationToken);
    }

    public override void Dispose()
    {
        processingCancellation.Dispose();
        slots.Dispose();
        base.Dispose();
    }

    private void Start(QueuedJob job)
    {
        // Slots were counted before reading, and only this loop takes them, so one is free.
        slots.Wait(0);

        // Registered before it starts, so the job cannot finish (and remove itself) before being added.
        var run = new Task<Task>(() => HandleAsync(job, processingCancellation.Token));
        inFlight[job.EntryId] = run.Unwrap();
        run.Start(TaskScheduler.Default);
    }

    private async Task HandleAsync(QueuedJob job, CancellationToken cancellationToken)
    {
        try
        {
            if (job.Message is not { } message)
            {
                // Unreadable: retrying cannot help. The queue already logged it.
                await queue.AcknowledgeAsync(job.EntryId, cancellationToken);
                return;
            }

            using var scope = logger.BeginScope(new Dictionary<string, object?>
            {
                ["TraceId"] = message.TraceId,
                ["JobId"] = message.JobId,
                ["JobType"] = message.Type,
                ["DocumentId"] = message.DocumentId,
                ["ClientId"] = message.ClientId,
            });

            var giveUp = job.Deliveries > MaxDeliveries;
            var outcome = await ProcessAsync(message, giveUp, cancellationToken);
            await queue.AcknowledgeAsync(job.EntryId, cancellationToken);
            LogProcessed(logger, outcome, job.Deliveries);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            LogInterrupted(logger, job.EntryId);
        }
        catch (Exception exception)
        {
            // Not acknowledged: it is claimed again after 60 s. Check the database before reading more.
            LogJobFailed(logger, exception, job.EntryId, job.Deliveries);
            Volatile.Write(ref databaseCheckedUntilMs, 0);
        }
        finally
        {
            inFlight.TryRemove(job.EntryId, out _);
            slots.Release();
        }
    }

    private async Task<JobOutcome> ProcessAsync(JobMessage message, bool giveUp, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // A new scope per attempt: a conflict leaves the context with stale entities.
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.SetJobClient(message.ClientId);
                var processJob = scope.ServiceProvider.GetRequiredService<ProcessJob>();
                return giveUp
                    ? await processJob.GiveUpAsync(message, cancellationToken)
                    : await processJob.ExecuteAsync(message, cancellationToken);
            }
            catch (ConcurrencyConflictException) when (attempt < MaxConflictRetries)
            {
                // Another operation changed the document first (ADR 0010): run again on the current state.
                LogConflict(logger, attempt);
            }
        }
    }

    private async Task<bool> IsDatabaseAvailableAsync(CancellationToken cancellationToken)
    {
        if (Environment.TickCount64 < Volatile.Read(ref databaseCheckedUntilMs))
        {
            return true;
        }

        var report = await health.CheckHealthAsync(check => check.Name == HealthChecksBuilderExtensions.DatabaseCheck, cancellationToken);
        var available = report.Status == HealthStatus.Healthy;
        if (available)
        {
            Volatile.Write(ref databaseCheckedUntilMs, Environment.TickCount64 + DatabaseCheckValidityMs);
            if (databaseDown)
            {
                LogDatabaseBack(logger);
            }
        }
        else if (!databaseDown)
        {
            LogDatabaseDown(logger);
        }

        databaseDown = !available;
        return available;
    }

    private async Task EnsureQueueAsync(CancellationToken stoppingToken)
    {
        while (true)
        {
            try
            {
                await queue.EnsureCreatedAsync(stoppingToken);
                return;
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                LogQueueFailed(logger, exception);
                await Task.Delay(RetryDelay, stoppingToken);
            }
        }
    }

    private static async Task DelayIgnoringStop(TimeSpan delay, CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(delay, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Stopping: the loop ends on its own.
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {Outcome} on delivery {Deliveries}.")]
    private static partial void LogProcessed(ILogger logger, JobOutcome outcome, int deliveries);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Concurrency conflict on attempt {Attempt}; running the job again.")]
    private static partial void LogConflict(ILogger logger, int attempt);

    [LoggerMessage(Level = LogLevel.Error, Message = "Job of message {EntryId} failed on delivery {Deliveries}; it stays pending and will be claimed again.")]
    private static partial void LogJobFailed(ILogger logger, Exception exception, string entryId, int deliveries);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Job of message {EntryId} interrupted by shutdown; it stays pending for another worker.")]
    private static partial void LogInterrupted(ILogger logger, string entryId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading the queue failed; retrying shortly.")]
    private static partial void LogQueueFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "PostgreSQL does not answer: not reading nor claiming messages until it does.")]
    private static partial void LogDatabaseDown(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "PostgreSQL answers again: reading messages.")]
    private static partial void LogDatabaseBack(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Stopping: waiting for {Count} jobs in progress.")]
    private static partial void LogStopping(ILogger logger, int count);
}
