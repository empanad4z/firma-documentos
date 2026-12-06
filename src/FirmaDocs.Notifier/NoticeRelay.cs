using FirmaDocs.Application.Notices;

namespace FirmaDocs.Notifier;

/// <summary>
/// Sends the client notices from the outbox (ADR 0020, ADR 0021). It reserves only as many due notices as it has free
/// sends, without going over each client's limit, and sends each one in its own scope, at the same time as the others
/// and outside any transaction. It looks again about once a second, or as soon as a send finishes. Public so the tests
/// can run one pass.
/// </summary>
public sealed partial class NoticeRelay(IServiceScopeFactory scopes, NoticeRelaySettings settings, ILogger<NoticeRelay> logger)
    : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    private readonly Lock gate = new();
    private readonly Dictionary<Guid, int> sendingByClient = [];
    private readonly List<Task> sends = [];
    private int sending;
    private TaskCompletionSource sendFinished = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// One pass: reserves up to as many due notices as there are free sends, within each client's limit, and starts
    /// sending them without waiting for them.
    /// </summary>
    public async Task<NoticePass> StartDueAsync(CancellationToken cancellationToken)
    {
        int free;
        Dictionary<Guid, int> inProgress;
        lock (gate)
        {
            free = settings.MaxConcurrency - sending;
            inProgress = new Dictionary<Guid, int>(sendingByClient);
        }

        if (free == 0)
        {
            return new NoticePass(Requested: 0, Reserved: 0);
        }

        IReadOnlyList<ReservedNotice> reserved;
        await using (var scope = scopes.CreateAsyncScope())
        {
            reserved = await scope.ServiceProvider.GetRequiredService<ReserveDueNotices>()
                .ExecuteAsync(free, inProgress, settings.MaxConcurrencyPerClient, cancellationToken);
        }

        foreach (var notice in reserved)
        {
            Start(notice);
        }

        return new NoticePass(free, reserved.Count);
    }

    /// <summary>Waits for every send in progress: when stopping, and in the tests.</summary>
    public Task WhenIdleAsync()
    {
        lock (gate)
        {
            return Task.WhenAll(sends);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                Task finished;
                lock (gate)
                {
                    finished = sendFinished.Task;
                }

                var pass = await StartDueAsync(stoppingToken);

                // Every free send got a notice: more may be due, so look again without waiting.
                if (pass.Requested > 0 && pass.Reserved == pass.Requested)
                {
                    continue;
                }

                // No free send, or fewer due notices than free sends, or only of clients at their limit: look again
                // in a second or as soon as a send finishes and frees its place.
                await Task.WhenAny(finished, Task.Delay(PollInterval, stoppingToken));
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // A failure never stops the process (ADR 0021): the notices wait in PostgreSQL.
                LogFailed(logger, exception);
                try
                {
                    await Task.Delay(RetryDelay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        // The sends in progress take at most their time limit; what is cut short is sent again when its reservation
        // ends.
        await WhenIdleAsync();
    }

    private void Start(ReservedNotice notice)
    {
        lock (gate)
        {
            sending++;
            sendingByClient[notice.ClientId] = sendingByClient.GetValueOrDefault(notice.ClientId) + 1;
            sends.RemoveAll(send => send.IsCompleted);
            sends.Add(Task.Run(() => DeliverAsync(notice)));
        }
    }

    // Not cancelled when the process stops: a send lasts at most its time limit, and stopping waits for it.
    private async Task DeliverAsync(ReservedNotice notice)
    {
        try
        {
            using var _ = logger.BeginScope(new Dictionary<string, object> { ["NoticeId"] = notice.Id, ["ClientId"] = notice.ClientId });
            await using var scope = scopes.CreateAsyncScope();
            var outcome = await scope.ServiceProvider.GetRequiredService<DeliverNotice>().ExecuteAsync(notice, CancellationToken.None);
            Log(notice, outcome);
        }
        catch (Exception exception)
        {
            // Caught so it never stops the process (ADR 0021); the notice is sent again when its reservation ends.
            LogSendFailed(logger, exception, notice.Id, notice.Attempt);
        }
        finally
        {
            TaskCompletionSource finished;
            lock (gate)
            {
                sending--;
                if (--sendingByClient[notice.ClientId] == 0)
                {
                    sendingByClient.Remove(notice.ClientId);
                }

                finished = sendFinished;
                sendFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            finished.TrySetResult();
        }
    }

    private void Log(ReservedNotice notice, NoticeOutcome outcome)
    {
        switch (outcome.Result)
        {
            case NoticeResult.Delivered:
                LogDelivered(logger, notice.Id, notice.Attempt);
                break;
            case NoticeResult.Rescheduled:
                LogRescheduled(logger, notice.Id, notice.Attempt, outcome.Error);
                break;
            case NoticeResult.GivenUp:
                LogGivenUp(logger, notice.Id, notice.Attempt, outcome.Error);
                break;
            case NoticeResult.Discarded:
                LogDiscarded(logger, notice.Id);
                break;
            case NoticeResult.Skipped:
                LogSkipped(logger, notice.Id, notice.Attempt);
                break;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Notice {NoticeId} delivered on attempt {Attempt}.")]
    private static partial void LogDelivered(ILogger logger, Guid noticeId, int attempt);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Notice {NoticeId} failed on attempt {Attempt} ({Error}); it is sent again later.")]
    private static partial void LogRescheduled(ILogger logger, Guid noticeId, int attempt, string? error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Notice {NoticeId} failed on attempt {Attempt} ({Error}) and is not sent again.")]
    private static partial void LogGivenUp(ILogger logger, Guid noticeId, int attempt, string? error);

    [LoggerMessage(Level = LogLevel.Information, Message = "Notice {NoticeId} discarded: its client has no notice URL.")]
    private static partial void LogDiscarded(ILogger logger, Guid noticeId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Notice {NoticeId}: attempt {Attempt} is no longer the current one; another notifier records it.")]
    private static partial void LogSkipped(ILogger logger, Guid noticeId, int attempt);

    [LoggerMessage(Level = LogLevel.Error, Message = "Sending notice {NoticeId} failed on attempt {Attempt}; it is sent again when its reservation ends.")]
    private static partial void LogSendFailed(ILogger logger, Exception exception, Guid noticeId, int attempt);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reserving notices failed; retrying shortly. The notices wait in PostgreSQL.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}

/// <param name="Requested">The free sends the pass asked for; 0 when every send was busy.</param>
/// <param name="Reserved">The notices it reserved and started sending.</param>
public sealed record NoticePass(int Requested, int Reserved);
