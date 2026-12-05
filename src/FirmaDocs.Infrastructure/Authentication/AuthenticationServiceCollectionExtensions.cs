using FirmaDocs.Application.Authentication;
using Microsoft.Extensions.DependencyInjection;

namespace FirmaDocs.Infrastructure.Authentication;

public static class AuthenticationServiceCollectionExtensions
{
    /// <summary>Registers the API key lookup. Requires <c>AddPersistence</c>.</summary>
    public static IServiceCollection AddApiKeyStore(this IServiceCollection services) =>
        services.AddScoped<IApiKeyAuthenticator, ApiKeyAuthenticator>();

    /// <summary>Registers the signer token lookup. Requires <c>AddPersistence</c>.</summary>
    public static IServiceCollection AddSignerTokenStore(this IServiceCollection services) =>
        services.AddScoped<ISignerTokenAuthenticator, SignerTokenAuthenticator>();
}
