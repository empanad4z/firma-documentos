using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Documents.Events;
using static FirmaDocs.Domain.Tests.Documents.DocumentFactory;

namespace FirmaDocs.Domain.Tests.Documents;

// docs/estados.md: "— → RECEIVED: Recibir (Cliente)" and "— → WAITING: Se recibe el documento".
public class DocumentReceiveTests
{
    [Fact]
    public void Starts_in_RECEIVED_owned_by_the_client_that_sent_it()
    {
        var document = Receive();

        Assert.Equal(DocumentStatus.Received, document.Status);
        Assert.Equal(Client.Id, document.ClientId);
        Assert.Null(document.FailureReason);
        Assert.Equal(1, document.Version);
        Assert.Equal(Now, document.CreatedAt);
    }

    [Fact]
    public void Its_signers_wait_with_their_position_in_the_order_sent()
    {
        var document = Receive();

        Assert.All(document.Signers, signer => Assert.Equal(SignerStatus.Waiting, signer.Status));
        Assert.All(document.Signers, signer => Assert.Equal(Client.Id, signer.ClientId));
        Assert.Equal(["Trabajador", "RR. HH.", "Gerente"], document.Signers.OrderBy(s => s.Position).Select(s => s.Name));
        Assert.Equal([1, 2, 3], document.Signers.Select(s => s.Position).Order());
    }

    [Fact]
    public void Records_who_received_it_and_when()
    {
        var document = Receive();

        var received = Assert.IsType<DocumentReceived>(Assert.Single(document.Events));
        Assert.Equal(document.Id, received.DocumentId);
        Assert.Equal(Client.Id, received.ClientId);
        Assert.Equal(Client, received.Actor);
        Assert.Equal(Now, received.OccurredAt);
        Assert.Equal(1, received.Version);
    }

    [Fact]
    public void Only_a_client_can_send_a_document() =>
        Assert.Throws<ArgumentException>(() => Receive(actor: new Actor(ActorType.Support, Guid.NewGuid())));

    [Fact]
    public void Needs_at_least_one_signer() => Assert.Throws<ArgumentException>(() => Receive(signers: []));

    [Fact]
    public void Accepts_up_to_the_maximum_number_of_signers()
    {
        var tooMany = Enumerable.Range(1, Document.MaxSigners + 1).Select(SignerNumbered).ToList();

        Assert.Equal(Document.MaxSigners, Receive(signers: tooMany[..Document.MaxSigners]).Signers.Count);
        Assert.Throws<ArgumentException>(() => Receive(signers: tooMany));
    }

    [Fact]
    public void Rejects_the_same_RUT_twice() =>
        Assert.Throws<ArgumentException>(() => Receive(signers: [Signer("12.345.678-5"), Signer("12345678-5")]));

    [Fact]
    public void Rejects_an_expiration_date_that_already_passed() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Receive(expiresAt: Now));

    [Fact]
    public void Accepts_a_future_expiration_date() =>
        Assert.Equal(Now.AddDays(7), Receive(expiresAt: Now.AddDays(7)).ExpiresAt);

    // Builds a signer with a valid RUT whose number is the given one.
    private static NewSigner SignerNumbered(int number)
    {
        var rut = Enumerable.Range(0, 11)
            .Select(check => $"{number}-{(check == 10 ? "K" : check.ToString(System.Globalization.CultureInfo.InvariantCulture))}")
            .First(candidate => Rut.TryParse(candidate, out _));
        return Signer(rut, $"Firmante {number}");
    }
}
