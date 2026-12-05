using FirmaDocs.Infrastructure.Persistence;
using FirmaDocs.Infrastructure.Queue;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FirmaDocs.IntegrationTests.Jobs;

/// <summary>The services the dispatcher and the worker register, over the test's PostgreSQL and Redis.</summary>
internal static class JobServices
{
    public static ServiceProvider Build(string postgres, string redis, Action<IServiceCollection>? configure = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = postgres,
                ["ConnectionStrings:Redis"] = redis,
            })
            .Build();

        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddLogging();
        configure?.Invoke(services);
        services.AddPersistence().AddJobQueue();
        return services.BuildServiceProvider();
    }
}
