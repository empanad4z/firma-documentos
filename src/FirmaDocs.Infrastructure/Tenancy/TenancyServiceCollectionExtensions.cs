using FirmaDocs.Application.Tenancy;
using Microsoft.Extensions.DependencyInjection;

namespace FirmaDocs.Infrastructure.Tenancy;

public static class TenancyServiceCollectionExtensions
{
    /// <summary>The current client is the authenticated one (API).</summary>
    public static IServiceCollection AddActorTenant(this IServiceCollection services) =>
        services.AddScoped<ICurrentTenant, ActorTenant>();

    /// <summary>The current client is the one of the message being processed (worker); see <see cref="SetJobClient"/>.</summary>
    public static IServiceCollection AddJobTenant(this IServiceCollection services) =>
        services
            .AddScoped<JobTenant>()
            .AddScoped<ICurrentTenant>(provider => provider.GetRequiredService<JobTenant>());

    /// <summary>
    /// Sets the message's client as the current one in a new scope, before resolving anything that reads client data.
    /// A scope serves a single client.
    /// </summary>
    public static void SetJobClient(this IServiceProvider scopedServices, Guid clientId) =>
        scopedServices.GetRequiredService<JobTenant>().Set(clientId);
}
