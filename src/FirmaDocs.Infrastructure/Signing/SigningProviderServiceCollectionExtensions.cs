using FirmaDocs.Application.Signing;
using Microsoft.Extensions.DependencyInjection;

namespace FirmaDocs.Infrastructure.Signing;

public static class SigningProviderServiceCollectionExtensions
{
    /// <summary>Registers the simulated signing provider (ADR 0017). Only the worker calls the provider.</summary>
    public static IServiceCollection AddSimulatedSigningProvider(this IServiceCollection services)
    {
        services.AddOptions<SigningProviderOptions>()
            .BindConfiguration(SigningProviderOptions.SectionName)
            .Validate(options => options.MinDelay >= TimeSpan.Zero && options.MaxDelay >= options.MinDelay, "SigningProvider:MinDelay must be between 0 and SigningProvider:MaxDelay.")
            .Validate(options => options.FailureRate is >= 0 and <= 1, "SigningProvider:FailureRate must be between 0 and 1.")
            .ValidateOnStart();

        services.AddSingleton<ISigningProvider, SimulatedSigningProvider>();
        return services;
    }
}
