using FirmaDocs.Application.Actors;
using FirmaDocs.Infrastructure.Authentication;
using Microsoft.AspNetCore.Authorization;

namespace FirmaDocs.Api.Authentication;

public static class ApiKeyAuthenticationExtensions
{
    public static IServiceCollection AddApiKeyAuthentication(this IServiceCollection services)
    {
        services.AddApiKeyStore();
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentActor, HttpCurrentActor>();

        services.AddAuthentication(ApiKeyAuthenticationHandler.SchemeName)
            .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(
                ApiKeyAuthenticationHandler.SchemeName, configureOptions: null);

        services.AddAuthorizationBuilder()
            .AddPolicy(AuthorizationPolicies.Client, policy => policy.RequireAuthenticatedUser().RequireRole(Roles.Client))
            .AddPolicy(AuthorizationPolicies.Support, policy => policy.RequireAuthenticatedUser().RequireRole(Roles.Support))
            // Closed by default: an endpoint without its own policy still requires a valid key.
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        return services;
    }

    /// <summary>Adds the actor to the logging scope, so every log line of the request says who made it.</summary>
    public static IApplicationBuilder UseActorLogScope(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (ActorClaims.Read(context.User) is not { } actor)
            {
                await next(context);
                return;
            }

            var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("FirmaDocs.Api");
            using (logger.BeginScope(new Dictionary<string, object> { ["ActorType"] = actor.Type, ["ActorId"] = actor.Id }))
            {
                await next(context);
            }
        });
}
