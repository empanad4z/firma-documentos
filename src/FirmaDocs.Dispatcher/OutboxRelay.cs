using FirmaDocs.Application.Jobs;

namespace FirmaDocs.Dispatcher;

/// <summary>
/// Publishes the outbox's due jobs in the Redis queue about once a second (ADR 0004). While Redis is down the jobs
/// wait in PostgreSQL, and the API keeps receiving documents.
/// </summary>
internal sealed partial class OutboxRelay(IServiceScopeFactory scopes, IJobQueue queue, ILogger<OutboxRelay> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RetryUntilAsync(
            async () =>
            {
                await queue.EnsureCreatedAsync(stoppingToken);
                await queue.ConfigureDeduplicationAsync(stoppingToken);
            },
            stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var published = await scope.ServiceProvider.GetRequiredService<PublishPendingJobs>().ExecuteAsync(stoppingToken);
                if (published > 0)
                {
                    LogPublished(logger, published);
                }

                // A full batch means more are waiting: publish them without waiting.
                if (published < PublishPendingJobs.BatchSize)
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
                LogFailed(logger, exception);
                await Task.Delay(RetryDelay, stoppingToken);
            }
        }
    }

    private async Task RetryUntilAsync(Func<Task> action, CancellationToken stoppingToken)
    {
        while (true)
        {
            try
            {
                await action();
                return;
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                LogFailed(logger, exception);
                await Task.Delay(RetryDelay, stoppingToken);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Published {Count} jobs in the queue.")]
    private static partial void LogPublished(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Publishing the outbox failed; retrying shortly. The jobs wait in PostgreSQL.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
