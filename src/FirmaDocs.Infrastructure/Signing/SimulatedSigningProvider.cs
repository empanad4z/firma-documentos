using System.Buffers.Text;
using System.Security.Cryptography;
using FirmaDocs.Application.Signing;
using FirmaDocs.Domain.Documents;
using Microsoft.Extensions.Options;

namespace FirmaDocs.Infrastructure.Signing;

/// <summary>
/// Stands in for the signing provider (ADR 0017): it takes a random time between the configured delays and fails with
/// the configured probability. It signs nothing: the receipt is "sim_" plus 16 random bytes in base64url.
/// </summary>
internal sealed class SimulatedSigningProvider(IOptions<SigningProviderOptions> options, TimeProvider time) : ISigningProvider
{
    public const string ReceiptPrefix = "sim_";

    public async Task<SignatureReceipt> SignAsync(SigningRequest request, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var delay = settings.MinDelay + ((settings.MaxDelay - settings.MinDelay) * Random.Shared.NextDouble());
        await Task.Delay(delay, time, cancellationToken);

        if (Random.Shared.NextDouble() < settings.FailureRate)
        {
            throw new SigningProviderUnavailableException("The simulated signing provider is unavailable.");
        }

        return new SignatureReceipt(ReceiptPrefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16)), time.GetUtcNow());
    }
}
