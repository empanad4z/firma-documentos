using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Batches;
using static FirmaDocs.Domain.Tests.Documents.DocumentFactory;

namespace FirmaDocs.Domain.Tests.Batches;

// ADR 0024 and ADR 0025.
public class BatchTests
{
    [Fact]
    public void A_batch_keeps_its_client_and_counts()
    {
        var batch = Batch.Receive(Guid.CreateVersion7(Now), Client, documentCount: 3, invalidCount: 1, Now);

        Assert.Equal(Client.Id, batch.ClientId);
        Assert.Equal(3, batch.DocumentCount);
        Assert.Equal(1, batch.InvalidCount);
        Assert.Equal(Now, batch.CreatedAt);
        Assert.Null(batch.FinishedAt);
    }

    [Fact]
    public void A_batch_needs_a_valid_document_and_at_most_the_maximum()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Batch.Receive(Guid.NewGuid(), Client, 0, 2, Now));
        Assert.Throws<ArgumentOutOfRangeException>(() => Batch.Receive(Guid.NewGuid(), Client, Batch.MaxDocuments, 1, Now));
        Assert.Throws<ArgumentException>(() => Batch.Receive(Guid.NewGuid(), SupportPerson, 1, 0, Now));
        Assert.Throws<ArgumentException>(() => Batch.Receive(Guid.NewGuid(), Actor.System, 1, 0, Now));
    }

    [Fact]
    public void A_batch_finishes_once()
    {
        var batch = Batch.Receive(Guid.CreateVersion7(Now), Client, 1, 0, Now);

        batch.Finish(Now.AddMinutes(5));

        Assert.Equal(Now.AddMinutes(5), batch.FinishedAt);
        Assert.Throws<InvalidOperationException>(() => batch.Finish(Now.AddMinutes(6)));
    }
}
