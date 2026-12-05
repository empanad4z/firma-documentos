using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Domain.Tests.Documents;

/// <summary>Builds documents for the tests, with valid data unless a test changes it.</summary>
internal static class DocumentFactory
{
    public static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    public static readonly Actor Client = new(ActorType.Client, Guid.Parse("11111111-1111-1111-1111-111111111111"));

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
