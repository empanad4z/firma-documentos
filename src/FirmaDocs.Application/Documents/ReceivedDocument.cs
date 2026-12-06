using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Application.Documents;

/// <summary>
/// What the client gets back when a document is received. It carries no secrets, so a retry with the same
/// idempotency key can get it again exactly as it was.
/// </summary>
public sealed record ReceivedDocument(Guid Id, DocumentStatus Status, IReadOnlyList<ReceivedSigner> Signers)
{
    public static ReceivedDocument From(Document document) =>
        new(
            document.Id,
            document.Status,
            [.. document.Signers
                .OrderBy(signer => signer.Position)
                .Select(signer => new ReceivedSigner(
                    signer.Id, signer.Rut.ToString(), signer.Name, signer.Email.Value, signer.Role, signer.Position, signer.Status))]);
}

/// <param name="Role">The signer's place in the flow, such as "RR. HH." (ADR 0023).</param>
public sealed record ReceivedSigner(Guid Id, string Rut, string Name, string Email, string? Role, int Position, SignerStatus Status);
