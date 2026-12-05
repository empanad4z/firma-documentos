using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Domain.Tests.Documents;

/// <summary>Builds documents for the tests, with valid data unless a test changes it.</summary>
internal static class DocumentFactory
{
    public static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    public static readonly Actor Client = new(ActorType.Client, Guid.Parse("11111111-1111-1111-1111-111111111111"));

    public static readonly Actor OtherClient = new(ActorType.Client, Guid.Parse("22222222-2222-2222-2222-222222222222"));

    public static readonly Actor SupportPerson = new(ActorType.Support, Guid.Parse("33333333-3333-3333-3333-333333333333"));

    public static readonly DocumentFile File = new(Guid.CreateVersion7(), new string('a', DocumentFile.Sha256Length), 1024);

    public static NewSigner Signer(string rut, string name = "Ana Pérez") =>
        new(Rut.Parse(rut), name, Email.Parse("ana@example.com"));

    public static readonly IReadOnlyList<NewSigner> ThreeSigners =
        [Signer("11.111.111-1", "Trabajador"), Signer("12.345.678-5", "RR. HH."), Signer("10.000.013-K", "Gerente")];

    public static readonly DocumentFile SignedCopy = new(Guid.CreateVersion7(), new string('b', DocumentFile.Sha256Length), 2048);

    public static SignatureReceipt Receipt(DateTimeOffset issuedAt) => new($"sim_{Guid.NewGuid():N}", issuedAt);

    /// <summary>The signer acting with its own token (ADR 0007).</summary>
    public static Actor ActorOf(Signer signer) => new(ActorType.Signer, signer.Id);

    /// <summary>The signers by position: the first one signs first in a sequential flow.</summary>
    public static IReadOnlyList<Signer> InOrder(Document document) => [.. document.Signers.OrderBy(signer => signer.Position)];

    /// <summary>A document whose flow is open: IN_PROGRESS.</summary>
    public static Document Prepared(SigningOrder signingOrder = SigningOrder.Sequential, DateTimeOffset? expiresAt = null, IReadOnlyList<NewSigner>? signers = null)
    {
        var document = Receive(signingOrder, signers, expiresAt);
        document.Prepare(Actor.System, Now);
        document.ClearEvents();
        return document;
    }

    /// <summary>The signer at that position signs: PENDING to SIGNING.</summary>
    public static Signer SignAt(Document document, int position, DateTimeOffset at)
    {
        var signer = InOrder(document)[position];
        document.Sign(signer.Id, ActorOf(signer), at);
        document.ClearEvents();
        return signer;
    }

    /// <summary>The system applies the signer's signature, with the signed copy when it completes the document.</summary>
    public static void Apply(Document document, Signer signer, DateTimeOffset at)
    {
        document.ApplySignature(signer.Id, Receipt(at), document.IsCompletedBy(signer.Id) ? SignedCopy : null, Actor.System, at);
        document.ClearEvents();
    }

    /// <summary>A document in each final state, reached through its operations.</summary>
    public static Document InFinalState(DocumentStatus status)
    {
        var at = Now.AddMinutes(1);
        switch (status)
        {
            case DocumentStatus.Completed:
                var completed = Prepared(SigningOrder.Parallel, signers: [Signer("11.111.111-1")]);
                Apply(completed, SignAt(completed, 0, at), at);
                return completed;
            case DocumentStatus.Rejected:
                var rejected = Prepared();
                var signer = InOrder(rejected)[0];
                rejected.Reject(signer.Id, "No corresponde.", ActorOf(signer), at);
                rejected.ClearEvents();
                return rejected;
            case DocumentStatus.Cancelled:
                var cancelled = Prepared();
                cancelled.Cancel(Client, at);
                cancelled.ClearEvents();
                return cancelled;
            case DocumentStatus.Expired:
                var expired = Prepared(expiresAt: Now.AddHours(1));
                expired.Expire(Actor.System, Now.AddHours(2));
                expired.ClearEvents();
                return expired;
            default:
                throw new ArgumentOutOfRangeException(nameof(status), status, "Not a final state.");
        }
    }

    /// <summary>A document whose preparation failed: FAILED with the reason, its signers WAITING.</summary>
    public static Document PreparationFailed(FailureReason reason, DateTimeOffset? expiresAt = null)
    {
        var document = Receive(expiresAt: expiresAt);
        document.FailPreparation(reason, Actor.System, Now);
        document.ClearEvents();
        return document;
    }

    /// <summary>
    /// A parallel document whose first signature failed after its automatic attempts, while the second is still SIGNING:
    /// FAILED with SIGNING_PROVIDER_UNAVAILABLE.
    /// </summary>
    public static Document SignatureFailed(DateTimeOffset? expiresAt = null)
    {
        var at = Now.AddMinutes(1);
        var document = Prepared(SigningOrder.Parallel, expiresAt);
        var failing = SignAt(document, 0, at);
        SignAt(document, 1, at);
        document.FailSignature(failing.Id, FailureReason.SigningProviderUnavailable, Actor.System, at);
        document.ClearEvents();
        return document;
    }

    public static Document Receive(
        SigningOrder signingOrder = SigningOrder.Sequential,
        IReadOnlyList<NewSigner>? signers = null,
        DateTimeOffset? expiresAt = null,
        Actor? actor = null) =>
        Document.Receive(
            Guid.CreateVersion7(Now),
            new DocumentDetails("Contrato laboral", "Contrato a plazo fijo", "Contrato", """{"employeeId":"E-42"}"""),
            signingOrder,
            expiresAt,
            signers ?? ThreeSigners,
            File,
            actor ?? Client,
            Now);
}
