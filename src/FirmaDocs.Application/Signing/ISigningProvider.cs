using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Application.Signing;

/// <summary>
/// The signing provider (ADR 0017): it signs the SHA-256 of the original PDF and returns a receipt (ADR 0013).
/// Slow and not always available; the worker calls it with a time limit and retries through the outbox (ADR 0005).
/// </summary>
public interface ISigningProvider
{
    /// <exception cref="SigningProviderUnavailableException">A transient failure: the job is retried later.</exception>
    Task<SignatureReceipt> SignAsync(SigningRequest request, CancellationToken cancellationToken);
}

/// <param name="RequestId">
/// The signer's id: the same in every retry, so a real provider can discard a repeated request (ADR 0017).
/// </param>
/// <param name="DocumentSha256">SHA-256 of the original PDF, in lowercase hexadecimal.</param>
public sealed record SigningRequest(Guid RequestId, string DocumentSha256, string SignerRut, string SignerName);

/// <summary>The provider did not sign now but may later: the job is rescheduled (ADR 0005).</summary>
public sealed class SigningProviderUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);
