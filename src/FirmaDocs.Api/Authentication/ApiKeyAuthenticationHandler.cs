using System.Text.Encodings.Web;
using FirmaDocs.Application.Authentication;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace FirmaDocs.Api.Authentication;

/// <summary>
/// Validates the X-Api-Key header and turns its owner into the request's actor (ADR 0007).
/// Without a key, or with an invalid or revoked one, the request is not authenticated and protected routes answer 401.
/// </summary>
public sealed class ApiKeyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IApiKeyAuthenticator authenticator)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "ApiKey";
    public const string HeaderName = "X-Api-Key";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(HeaderName, out var values))
        {
            return AuthenticateResult.NoResult();
        }

        // Never log the key itself (ADR 0007).
        if (values.Count != 1 || string.IsNullOrEmpty(values[0]))
        {
            return AuthenticateResult.Fail("Malformed API key header.");
        }

        var actor = await authenticator.AuthenticateAsync(values[0]!, Context.RequestAborted);
        if (actor is null)
        {
            Logger.LogInformation("Rejected an invalid or revoked API key.");
            return AuthenticateResult.Fail("Invalid or revoked API key.");
        }

        var principal = new System.Security.Claims.ClaimsPrincipal(ActorClaims.CreateIdentity(actor, SchemeName));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = SchemeName;
        return Task.CompletedTask;
    }
}
