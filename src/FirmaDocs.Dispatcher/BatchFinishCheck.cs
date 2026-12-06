using FirmaDocs.Application.Batches;
using FirmaDocs.Application.Persistence;
using FirmaDocs.Infrastructure.Tenancy;

namespace FirmaDocs.Dispatcher;

/// <summary>
/// The periodic check that records the batches whose documents are all settled, with their batch.finished notice
/// (ADR 0025). It finds them across every client, as the expiration check does with documents (ADR 0008), and finishes
/// each one in its own scope, with its client as the current one. Public so the tests can run one pass.
/// </summary>
public sealed partial class BatchFinishCheck(
    IServiceScopeFactory scopes,
    BatchFinishSettings settings,
    TimeProvider time,
    ILogger<BatchFinishCheck> logger) : BackgroundService
{
    public const int BatchSize = 100;

    /// <summary>
    /// One pass: finishes up to <see cref="BatchSize"/> batches. A batch another dispatcher finished first is skipped;
    /// a settled document never goes back, so a batch found here finishes now or in the next pass.
    /// </summary>
    public async Task<BatchFinishPass> FinishDueAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<FinishedBatch> due;
        await using (var scope = scopes.CreateAsyncScope())
        {
            due = await scope.ServiceProvider.GetRequiredService<IFinishedBatches>()
                .FindDueAsync(time.GetUtcNow(), BatchSize, cancellationToken);
        }

        var finished = 0;
        foreach (var batch in due)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.SetJobClient(batch.ClientId);
                if (await scope.ServiceProvider.GetRequiredService<FinishBatch>().ExecuteAsync(batch.BatchId, cancellationToken))
                {
                    finished++;
                    LogFinished(logger, batch.BatchId, batch.ClientId);
                }
            }
            catch (ConcurrencyConflictException)
            {
                LogAlreadyFinished(logger, batch.BatchId);
            }
        }

        return new BatchFinishPass(due.Count, finished);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(settings.Interval, time);
        do
        {
            try
            {
                BatchFinishPass pass;
                do
                {
                    pass = await FinishDueAsync(stoppingToken);
                }

                // A full pass with progress means more are due: go on without waiting.
                while (pass.Found == BatchSize && pass.Finished > 0);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                LogFailed(logger, exception);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Batch {BatchId} of client {ClientId} finished.")]
    private static partial void LogFinished(ILogger logger, Guid batchId, Guid clientId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Batch {BatchId} was finished by another dispatcher first.")]
    private static partial void LogAlreadyFinished(ILogger logger, Guid batchId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The batch finish check failed; it runs again in the next interval.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}

/// <param name="Found">Batches found with every document settled in this pass.</param>
/// <param name="Finished">How many of them were finished, with their notice.</param>
public sealed record BatchFinishPass(int Found, int Finished);

/// <param name="Interval">How often the check runs: batch.finished arrives up to this long after the batch finishes.</param>
public sealed record BatchFinishSettings(TimeSpan Interval)
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromMinutes(1);
}
