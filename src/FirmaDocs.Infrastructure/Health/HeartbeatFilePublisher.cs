using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace FirmaDocs.Infrastructure.Health;

/// <summary>
/// Health signal for processes without HTTP endpoints, the worker, the dispatcher and the notifier (ADRs 0002 and
/// 0021): while every check passes, the file is rewritten on each run; when one fails, it is deleted. Docker considers
/// the container healthy while the file is recent.
/// </summary>
internal sealed class HeartbeatFilePublisher(string path, ILogger<HeartbeatFilePublisher> logger) : IHealthCheckPublisher
{
    public async Task PublishAsync(HealthReport report, CancellationToken cancellationToken)
    {
        if (report.Status == HealthStatus.Healthy)
        {
            await File.WriteAllTextAsync(path, DateTimeOffset.UtcNow.ToString("O"), cancellationToken);
            return;
        }

        File.Delete(path);
        var failing = report.Entries.Where(entry => entry.Value.Status != HealthStatus.Healthy).Select(entry => entry.Key);
        logger.LogWarning("Health checks failing: {Checks}. Heartbeat file removed.", string.Join(", ", failing));
    }
}
