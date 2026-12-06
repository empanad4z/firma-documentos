using FirmaDocs.Application.Jobs;
using FirmaDocs.Infrastructure.Health;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace FirmaDocs.Infrastructure.Queue;

public static class QueueServiceCollectionExtensions
{
    /// <summary>
    /// The Redis job queue (ADR 0005), from ConnectionStrings:Redis. The worker and the dispatcher use it; the API
    /// does not, so it keeps receiving documents while Redis is down (ADR 0004), nor does the notifier (ADR 0021).
    /// </summary>
    public static IServiceCollection AddJobQueue(this IServiceCollection services)
    {
        services.AddSingleton<IConnectionMultiplexer>(provider =>
        {
            var connectionString = provider.GetRequiredService<IConfiguration>().GetConnectionString(RedisQueue.ConnectionStringName);
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException($"ConnectionStrings:{RedisQueue.ConnectionStringName} is required.");
            }

            // Starts even if Redis is down, and reconnects when it comes back.
            var options = ConfigurationOptions.Parse(connectionString);
            options.AbortOnConnectFail = false;
            return ConnectionMultiplexer.Connect(options);
        });
        services.AddSingleton<IJobQueue, RedisStreamsQueue>();
        return services;
    }

    /// <summary>Checks that Redis answers. Requires <see cref="AddJobQueue"/>.</summary>
    public static IHealthChecksBuilder AddRedisCheck(this IHealthChecksBuilder builder) =>
        builder.AddCheck<RedisHealthCheck>("redis", tags: [HealthChecksBuilderExtensions.ReadyTag]);
}
