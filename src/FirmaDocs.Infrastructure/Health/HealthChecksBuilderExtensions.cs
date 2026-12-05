using FirmaDocs.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace FirmaDocs.Infrastructure.Health;

public static class HealthChecksBuilderExtensions
{
    /// <summary>Tag of the checks that decide whether a process can serve traffic.</summary>
    public const string ReadyTag = "ready";

    public const string DatabaseCheck = "database";

    /// <summary>Checks that PostgreSQL accepts connections. Requires <c>AddPersistence</c>.</summary>
    public static IHealthChecksBuilder AddDatabaseCheck(this IHealthChecksBuilder builder) =>
        builder.AddDbContextCheck<FirmaDocsDbContext>(DatabaseCheck, tags: [ReadyTag]);

    /// <summary>Runs the checks every 10 seconds and keeps a heartbeat file while they pass.</summary>
    public static IHealthChecksBuilder AddHeartbeatFile(this IHealthChecksBuilder builder, string path = "/tmp/healthy")
    {
        builder.Services.Configure<HealthCheckPublisherOptions>(options =>
        {
            options.Delay = TimeSpan.FromSeconds(2);
            options.Period = TimeSpan.FromSeconds(10);
        });
        builder.Services.AddSingleton<IHealthCheckPublisher>(provider =>
            new HeartbeatFilePublisher(path, provider.GetRequiredService<ILogger<HeartbeatFilePublisher>>()));

        return builder;
    }
}
