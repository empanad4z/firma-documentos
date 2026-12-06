using FirmaDocs.Application.Housekeeping;

namespace FirmaDocs.Dispatcher;

/// <summary>
/// Every 10 minutes, removes the completed jobs and notices, the failed notices and the expired idempotency keys
/// (ADR 0004, ADR 0015).
/// </summary>
internal sealed partial class Housekeeping(IServiceScopeFactory scopes, ILogger<Housekeeping> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var (completed, failedNotices, keys) = await scope.ServiceProvider.GetRequiredService<RemoveExpiredRecords>().ExecuteAsync(stoppingToken);
                if (completed + failedNotices + keys > 0)
                {
                    LogRemoved(logger, completed, failedNotices, keys);
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                LogFailed(logger, exception);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Removed {Completed} completed outbox messages, {FailedNotices} failed notices and {Keys} expired idempotency keys.")]
    private static partial void LogRemoved(ILogger logger, int completed, int failedNotices, int keys);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Housekeeping failed; it runs again in the next interval.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
