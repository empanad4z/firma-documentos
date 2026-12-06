using FirmaDocs.Domain.Batches;
using FirmaDocs.Domain.Documents;
using static FirmaDocs.Domain.Tests.Documents.DocumentFactory;

namespace FirmaDocs.Domain.Tests.Batches;

// ADR 0025: a document is settled in a final state, or FAILED and no longer retryable.
public class BatchProgressTests
{
    private static readonly DateTimeOffset ExpiresAt = Now.AddHours(1);

    private static readonly Func<Document, bool> SettledBefore = BatchProgress.IsSettled(ExpiresAt.AddMinutes(-1)).Compile();

    private static readonly Func<Document, bool> SettledAfter = BatchProgress.IsSettled(ExpiresAt).Compile();

    public static TheoryData<string> States =>
    [
        "RECEIVED", "IN_PROGRESS", "COMPLETED", "REJECTED", "CANCELLED", "EXPIRED",
        "FAILED_PDF_UNREADABLE", "FAILED_PROCESSING_ERROR", "FAILED_SIGNING_PROVIDER_UNAVAILABLE",
    ];

    [Fact]
    public void A_document_in_progress_is_not_settled()
    {
        Assert.False(SettledAfter(Receive(expiresAt: ExpiresAt)));
        Assert.False(SettledAfter(Prepared(expiresAt: ExpiresAt)));
    }

    [Theory]
    [InlineData(DocumentStatus.Completed)]
    [InlineData(DocumentStatus.Rejected)]
    [InlineData(DocumentStatus.Cancelled)]
    [InlineData(DocumentStatus.Expired)]
    public void A_document_in_a_final_state_is_settled(DocumentStatus status) =>
        Assert.True(SettledBefore(InFinalState(status)));

    [Fact]
    public void An_unreadable_pdf_is_settled_at_once() =>
        Assert.True(SettledBefore(PreparationFailed(FailureReason.PdfUnreadable, ExpiresAt)));

    [Fact]
    public void A_retryable_failure_settles_when_its_expiration_date_passes()
    {
        Assert.False(SettledBefore(PreparationFailed(FailureReason.ProcessingError, ExpiresAt)));
        Assert.True(SettledAfter(PreparationFailed(FailureReason.ProcessingError, ExpiresAt)));
        Assert.False(SettledBefore(SignatureFailed(ExpiresAt)));
        Assert.True(SettledAfter(SignatureFailed(ExpiresAt)));
    }

    [Fact]
    public void A_retryable_failure_without_expiration_date_is_never_settled() =>
        Assert.False(BatchProgress.IsSettled(Now.AddYears(10)).Compile()(PreparationFailed(FailureReason.ProcessingError)));

    // The rule is written out for the database; it must say what Document.IsFinal and Document.Retry say, in every
    // state, before and after the expiration date.
    [Theory]
    [MemberData(nameof(States))]
    public void The_rule_agrees_with_the_final_states_and_with_retrying(string state)
    {
        foreach (var (now, settled) in new[] { (ExpiresAt.AddMinutes(-1), SettledBefore), (ExpiresAt, SettledAfter) })
        {
            var document = Build(state);
            var expected = Document.IsFinal(document.Status) || (document.Status == DocumentStatus.Failed && !CanRetry(Build(state), now));

            Assert.Equal(expected, settled(document));
        }
    }

    [Fact]
    public void A_batch_finishes_when_no_document_is_unsettled()
    {
        Assert.Equal(BatchStatus.Finished, BatchProgress.StatusOf(unsettled: 0));
        Assert.Equal(BatchStatus.InProgress, BatchProgress.StatusOf(unsettled: 1));
    }

    private static bool CanRetry(Document document, DateTimeOffset now)
    {
        try
        {
            document.Retry(SupportPerson, now);
            return true;
        }
        catch (DomainException)
        {
            return false;
        }
    }

    private static Document Build(string state) => state switch
    {
        "RECEIVED" => Receive(expiresAt: ExpiresAt),
        "IN_PROGRESS" => Prepared(expiresAt: ExpiresAt),
        "COMPLETED" => InFinalState(DocumentStatus.Completed),
        "REJECTED" => InFinalState(DocumentStatus.Rejected),
        "CANCELLED" => InFinalState(DocumentStatus.Cancelled),
        "EXPIRED" => InFinalState(DocumentStatus.Expired),
        "FAILED_PDF_UNREADABLE" => PreparationFailed(FailureReason.PdfUnreadable, ExpiresAt),
        "FAILED_PROCESSING_ERROR" => PreparationFailed(FailureReason.ProcessingError, ExpiresAt),
        "FAILED_SIGNING_PROVIDER_UNAVAILABLE" => SignatureFailed(ExpiresAt),
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
    };
}
