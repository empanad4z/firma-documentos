using FirmaDocs.Application.Actors;
using FirmaDocs.Infrastructure.Authentication;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;

namespace FirmaDocs.Api.Authentication;

public static class ActorAuthenticationExtensions
{
    /// <summary>Picks the scheme by header: X-Signer-Token for a signer, otherwise X-Api-Key (ADR 0007).</summary>
    public const string DefaultScheme = "Actor";

    public static IServiceCollection AddActorAuthentication(this IServiceCollection services)
    {
        services.AddApiKeyStore();
        services.AddSignerTokenStore();
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentActor, HttpCurrentActor>();

        services.AddAuthentication(DefaultScheme)
            .AddPolicyScheme(DefaultScheme, displayName: null, options => options.ForwardDefaultSelector = context =>
                context.Request.Headers.ContainsKey(SignerTokenAuthenticationHandler.HeaderName)
                    ? SignerTokenAuthenticationHandler.SchemeName
                    : ApiKeyAuthenticationHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.SchemeName, configureOptions: null)
            .AddScheme<AuthenticationSchemeOptions, SignerTokenAuthenticationHandler>(SignerTokenAuthenticationHandler.SchemeName, configureOptions: null);

        services.AddAuthorizationBuilder()
            .AddPolicy(AuthorizationPolicies.Client, policy => policy.RequireAuthenticatedUser().RequireRole(Roles.Client))
            .AddPolicy(AuthorizationPolicies.Support, policy => policy.RequireAuthenticatedUser().RequireRole(Roles.Support))
            .AddPolicy(AuthorizationPolicies.Signer, policy => policy.RequireAuthenticatedUser().RequireRole(Roles.Signer))
            // Closed by default: an endpoint without its own policy still requires a valid key or token.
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
