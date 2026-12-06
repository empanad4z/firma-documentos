using System.Security.Claims;
using System.Text.Encodings.Web;
using FirmaDocs.Application.Authentication;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace FirmaDocs.Api.Authentication;

/// <summary>
/// Validates the X-Signer-Token header and turns its signer into the request's actor (ADR 0007). An unknown token, or
/// one voided by a newer one, answers 401; an expired one too, saying so, so the signer asks the client for a new one
/// (ADR 0016).
/// </summary>
public sealed class SignerTokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    ISignerTokenAuthenticator authenticator,
    TimeProvider time)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "SignerToken";
    public const string HeaderName = "X-Signer-Token";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(HeaderName, out var values))
        {
            return AuthenticateResult.NoResult();
        }

        // Never log the token itself (ADR 0007).
        if (values.Count != 1 || string.IsNullOrEmpty(values[0]))
        {
            return AuthenticateResult.Fail("Malformed signer token header.");
        }

        var signer = await authenticator.AuthenticateAsync(values[0]!, Context.RequestAborted);
        if (signer is null)
        {
            Logger.LogInformation("Rejected an unknown or voided signer token.");
            return AuthenticateResult.Fail("Unknown or voided signer token.");
        }

        if (time.GetUtcNow() >= signer.ExpiresAt)
        {
            Logger.LogInformation("Rejected an expired token of signer {SignerId}.", signer.SignerId);
            return AuthenticateResult.Fail(new ExpiredSignerTokenException());
        }

        var principal = new ClaimsPrincipal(ActorClaims.CreateIdentity(signer, SchemeName));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = SchemeName;

        var result = await HandleAuthenticateOnceSafeAsync();
        if (result.Failure is ExpiredSignerTokenException)
        {
            await Context.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
            {
                HttpContext = Context,
                ProblemDetails =
                {
                    Status = StatusCodes.Status401Unauthorized,
                    Title = "Signer token expired",
                    Detail = "The signer token expired. Ask the document's owner for a new one.",
                },
            });
        }
    }

    private sealed class ExpiredSignerTokenException() : Exception("Expired signer token.");
}
