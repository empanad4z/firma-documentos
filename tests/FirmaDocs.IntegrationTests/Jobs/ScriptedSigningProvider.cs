using System.Collections.Concurrent;
using FirmaDocs.Application.Signing;
using FirmaDocs.Domain.Documents;

namespace FirmaDocs.IntegrationTests.Jobs;

/// <summary>
/// A signing provider that answers as the test says and records every call. It can pause before answering, which is
/// after the worker read the document and before it saves the result.
/// </summary>
internal sealed class ScriptedSigningProvider : ISigningProvider
{
    private readonly ConcurrentQueue<SigningRequest> requests = new();

    public Func<SigningRequest, CancellationToken, Task<SignatureReceipt>> Answer { get; set; } = Signs;

    public Hook BeforeAnswer { get; } = new();

    public IReadOnlyCollection<SigningRequest> Requests => requests;

    public async Task<SignatureReceipt> SignAsync(SigningRequest request, CancellationToken cancellationToken)
    {
        requests.Enqueue(request);
        await BeforeAnswer.WaitAsync();
        return await Answer(request, cancellationToken);
    }

    public static Task<SignatureReceipt> Signs(SigningRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(new SignatureReceipt($"test_{Guid.NewGuid():N}", DateTimeOffset.UtcNow));

    public static Task<SignatureReceipt> Unavailable(SigningRequest request, CancellationToken cancellationToken) =>
        throw new SigningProviderUnavailableException("The test provider is unavailable.");

    /// <summary>Never answers: only the worker's time limit ends the call.</summary>
    public static async Task<SignatureReceipt> Hangs(SigningRequest request, CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        throw new InvalidOperationException("Unreachable.");
    }
}
