using FirmaDocs.Infrastructure.Health;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

namespace FirmaDocs.Api.Health;

public static class HealthEndpoints
{
    /// <summary>
    /// /health/live: the process answers (no dependencies). /health/ready: it can serve requests (PostgreSQL reachable).
    /// Both are anonymous and only report Healthy or Unhealthy.
    /// </summary>
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false })
            .AllowAnonymous();
        routes.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains(HealthChecksBuilderExtensions.ReadyTag) })
            .AllowAnonymous();

        return routes;
    }
}
