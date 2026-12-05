using FirmaDocs.Application.Tenancy;
using Microsoft.Extensions.DependencyInjection;

namespace FirmaDocs.Infrastructure.Tenancy;

public static class TenancyServiceCollectionExtensions
{
    /// <summary>The current client is the authenticated one (API).</summary>
    public static IServiceCollection AddActorTenant(this IServiceCollection services) =>
        services.AddScoped<ICurrentTenant, ActorTenant>();
}
