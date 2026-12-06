using System.Globalization;
using System.Text;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Application.Notices;
using FirmaDocs.Infrastructure.Persistence.Seeding;
using FirmaDocs.Infrastructure.Webhooks;
using FirmaDocs.Notifier;
using static FirmaDocs.IntegrationTests.Notices.NoticeScenario;

namespace FirmaDocs.IntegrationTests.Notices;

// ADR 0020: a notice arrives with the three Standard Webhooks headers and a signature the test computes on its own; a
// 500, a redirect or the time limit are retried on the schedule and the eighth attempt leaves it failed; a client
// without a URL discards it, and each attempt goes to the URL registered at that moment.
// ADR 0021: an expired reservation is sent again with the same webhook-id; two notifiers never send the same notice;
// with every send busy no more notices are reserved; a slow client takes only its share of the sends.
public sealed class DeliverNoticesTests(PostgresFixture postgres) : IAsyncLifetime
{
    private NoticeScenario scenario = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private WebhookReceiver Receiver => scenario.Receiver;

    public async ValueTask InitializeAsync() => scenario = await NoticeScenario.StartAsync(postgres);

    public ValueTask DisposeAsync() => scenario.DisposeAsync();

    [Fact]
    public async Task A_notice_arrives_with_the_three_headers_and_a_signature_the_test_computes()
    {
        var secret = await scenario.SetWebhookAsync(DemoData.ClientAId, Receiver.Url("/a"));
        var notice = await scenario.NoticeAsync(DemoData.ClientAId);

        Assert.Equal(new NoticePass(8, 1), await PassAsync(scenario.Notifier()));

        var received = Assert.Single(Receiver.At("/a"));
        Assert.Equal(notice.Id.ToString(), received.Headers["webhook-id"]);
        Assert.Equal(
            scenario.Clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            received.Headers["webhook-timestamp"]);
        AssertSigned(received, secret);
        Assert.Equal(notice.Payload, Encoding.UTF8.GetString(received.Body));
        Assert.StartsWith("application/json", received.Headers["content-type"], StringComparison.Ordinal);
        Assert.Equal("FirmaDocs-Webhooks/1.0", received.Headers["user-agent"]);

        var stored = await scenario.LoadAsync(notice.Id);
        Assert.Equal((OutboxStatus.Completed, 1, (string?)null), (stored.Status, stored.Attempt, stored.LastError));
    }

    [Theory]
    [InlineData("500")]
    [InlineData("redirect")]
    [InlineData("timeout")]
    public async Task A_failure_is_sent_again_on_the_schedule_and_the_eighth_leaves_the_notice_failed(string failure)
    {
        var answering = new Checkpoint();
        var (error, sender) = failure switch
        {
            "500" => ("HTTP 500", null),
            "redirect" => ("HTTP 302", null),
            _ => (NoticeErrors.Timeout, new WebhookSenderSettings(TimeSpan.FromMilliseconds(200))),
        };
        switch (failure)
        {
            case "500":
                Receiver.Respond("/a", 500);
                break;
            case "redirect":
                Receiver.Respond("/a", 302);
                break;
            default:
                Receiver.Hold("/a", new Hook { Pause = answering.PassAsync });
                break;
        }

        try
        {
            var secret = await scenario.SetWebhookAsync(DemoData.ClientAId, Receiver.Url("/a"));
            var notice = await scenario.NoticeAsync(DemoData.ClientAId);
            var notifier = scenario.Notifier(sender: sender);

            for (var attempt = 1; attempt <= NoticeSchedule.MaxAttempts; attempt++)
            {
                Assert.Equal(1, (await PassAsync(notifier)).Reserved);
                var stored = await scenario.LoadAsync(notice.Id);
                Assert.Equal((attempt, error), (stored.Attempt, stored.LastError));
                if (attempt == NoticeSchedule.MaxAttempts)
                {
                    Assert.Equal(OutboxStatus.Failed, stored.Status);
                    Assert.NotNull(stored.CompletedAt);
                    break;
                }

                // The schedule's wait, with up to 20 % more (PostgreSQL keeps microseconds, hence the margin), and
                // nothing to send before it ends.
                Assert.Equal(OutboxStatus.Pending, stored.Status);
                var wait = NoticeSchedule.BaseWait(attempt);
                Assert.InRange(stored.AvailableAt - scenario.Clock.GetUtcNow(), wait - TimeSpan.FromMilliseconds(1), wait * 1.2);
                Assert.Equal(0, (await notifier.StartDueAsync(Cancellation)).Reserved);
                scenario.Clock.Advance(stored.AvailableAt - scenario.Clock.GetUtcNow() + TimeSpan.FromMilliseconds(1));
            }

            // Eight attempts of the same notice, each signed; the redirect was never followed.
            var received = Receiver.At("/a");
            Assert.Equal(NoticeSchedule.MaxAttempts, received.Count);
            Assert.All(received, request => Assert.Equal(notice.Id.ToString(), request.Headers["webhook-id"]));
            Assert.All(received, request => AssertSigned(request, secret));
            Assert.Empty(Receiver.At("/redirected"));
            Assert.Equal(new NoticePass(8, 0), await PassAsync(notifier));
        }
        finally
        {
            answering.Release();
        }
    }

    [Fact]
    public async Task A_client_without_a_url_discards_the_notice()
    {
        var notice = await scenario.NoticeAsync(DemoData.ClientBId);

        Assert.Equal(1, (await PassAsync(scenario.Notifier())).Reserved);

        var stored = await scenario.LoadAsync(notice.Id);
        Assert.Equal((OutboxStatus.Completed, NoticeErrors.NoWebhook), (stored.Status, stored.LastError));
        Assert.Empty(Receiver.Received);
    }

    [Fact]
    public async Task Each_attempt_goes_to_the_url_registered_at_that_moment()
    {
        Receiver.Respond("/old", 500);
        var secret = await scenario.SetWebhookAsync(DemoData.ClientAId, Receiver.Url("/old"));
        var notice = await scenario.NoticeAsync(DemoData.ClientAId);
        var notifier = scenario.Notifier();
        await PassAsync(notifier);

        // The secret stays when the URL changes, so the client's verification keeps working.
        Assert.Equal(secret, await scenario.SetWebhookAsync(DemoData.ClientAId, Receiver.Url("/new")));
        scenario.Clock.Advance(NoticeSchedule.BaseWait(1) * 1.2 + TimeSpan.FromMilliseconds(1));
        Assert.Equal(1, (await PassAsync(notifier)).Reserved);

        Assert.Single(Receiver.At("/old"));
        var received = Assert.Single(Receiver.At("/new"));
        Assert.Equal(notice.Id.ToString(), received.Headers["webhook-id"]);
        AssertSigned(received, secret);
        var delivered = await scenario.LoadAsync(notice.Id);
        Assert.Equal((OutboxStatus.Completed, 2), (delivered.Status, delivered.Attempt));
    }

    // A notifier that stops after sending and before recording the result: the reservation ends a minute later and
    // another notifier sends the notice again, with the same webhook-id, so the client can discard the repeat.
    [Fact]
    public async Task An_expired_reservation_is_sent_again_with_the_same_webhook_id()
    {
        var secret = await scenario.SetWebhookAsync(DemoData.ClientAId, Receiver.Url("/a"));
        var notice = await scenario.NoticeAsync(DemoData.ClientAId);
        var stopping = scenario.Notifier(
            decorate: services => services.Decorate<IWebhookSender>(inner => new StoppingAfterSendWebhookSender(inner)));
        var other = scenario.Notifier();

        Assert.Equal(1, (await PassAsync(stopping)).Reserved);
        var reserved = await scenario.LoadAsync(notice.Id);
        Assert.Equal((OutboxStatus.Pending, 1), (reserved.Status, reserved.Attempt));
        Assert.Equal(scenario.Clock.GetUtcNow() + ReserveDueNotices.Reservation, reserved.AvailableAt, TimeSpan.FromMilliseconds(1));
        Assert.Equal(0, (await PassAsync(other)).Reserved);

        scenario.Clock.Advance(ReserveDueNotices.Reservation + TimeSpan.FromMilliseconds(1));
        Assert.Equal(1, (await PassAsync(other)).Reserved);

        var received = Receiver.At("/a");
        Assert.Equal(2, received.Count);
        Assert.All(received, request => Assert.Equal(notice.Id.ToString(), request.Headers["webhook-id"]));
        Assert.All(received, request => AssertSigned(request, secret));
        var delivered = await scenario.LoadAsync(notice.Id);
        Assert.Equal((OutboxStatus.Completed, 2), (delivered.Status, delivered.Attempt));
    }

    // The first notifier stops with the rows locked and its reservation not committed; the second skips them.
    [Fact]
    public async Task Two_notifiers_never_send_the_same_notice()
    {
        await scenario.SetWebhookAsync(DemoData.ClientAId, Receiver.Url("/a"));
        await scenario.SetWebhookAsync(DemoData.ClientBId, Receiver.Url("/b"));
        Guid[] notices =
        [
            (await scenario.NoticeAsync(DemoData.ClientAId)).Id,
            (await scenario.NoticeAsync(DemoData.ClientAId)).Id,
            (await scenario.NoticeAsync(DemoData.ClientBId)).Id,
        ];
        var locked = new Checkpoint();
        var afterLocked = new Hook { Pause = locked.PassAsync };
        var holding = scenario.Notifier(decorate: services => services.Decorate<IOutbox>(inner => new PausingOutbox(inner, afterLocked)));
        var other = scenario.Notifier();

        var first = Task.Run(() => holding.StartDueAsync(Cancellation), Cancellation);
        await locked.Reached;
        Assert.Equal(new NoticePass(8, 0), await PassAsync(other));
        locked.Release();

        Assert.Equal(new NoticePass(8, 3), await first);
        await holding.WhenIdleAsync();
        Assert.Equal(notices.Order(), Receiver.Received.Select(request => Guid.Parse(request.Headers["webhook-id"])).Order());
    }

    [Fact]
    public async Task With_every_send_busy_no_more_notices_are_reserved()
    {
        var answering = new Checkpoint();
        var hold = new Hook { Pause = answering.PassAsync };
        Receiver.Hold("/a", hold);
        Receiver.Hold("/b", hold);
        await scenario.SetWebhookAsync(DemoData.ClientAId, Receiver.Url("/a"));
        await scenario.SetWebhookAsync(DemoData.ClientBId, Receiver.Url("/b"));
        await scenario.NoticeAsync(DemoData.ClientAId);
        await scenario.NoticeAsync(DemoData.ClientBId);
        var notifier = scenario.Notifier(new NoticeRelaySettings(MaxConcurrency: 2, MaxConcurrencyPerClient: 2));

        try
        {
            Assert.Equal(new NoticePass(2, 2), await notifier.StartDueAsync(Cancellation));
            await Receiver.WaitForAsync(2);
            var waiting = await scenario.NoticeAsync(DemoData.ClientBId);

            Assert.Equal(new NoticePass(0, 0), await notifier.StartDueAsync(Cancellation));
            Assert.Equal(0, (await scenario.LoadAsync(waiting.Id)).Attempt);

            answering.Release();
            await notifier.WhenIdleAsync();
            Assert.Equal(new NoticePass(2, 1), await PassAsync(notifier));
            Assert.Equal(OutboxStatus.Completed, (await scenario.LoadAsync(waiting.Id)).Status);
        }
        finally
        {
            answering.Release();
        }
    }

    // ADR 0021, "Por cliente": with 2 sends in progress to a client whose URL does not answer, the notice of another
    // client is reserved and sent, and the first client's third waits until one of its sends finishes.
    [Fact]
    public async Task A_client_whose_url_does_not_answer_takes_only_its_share_of_the_sends()
    {
        var answering = new Checkpoint();
        Receiver.Hold("/slow", new Hook { Pause = answering.PassAsync });
        await scenario.SetWebhookAsync(DemoData.ClientAId, Receiver.Url("/slow"));
        await scenario.SetWebhookAsync(DemoData.ClientBId, Receiver.Url("/fast"));
        for (var i = 0; i < 3; i++)
        {
            await scenario.NoticeAsync(DemoData.ClientAId);
            scenario.Clock.Advance(TimeSpan.FromMilliseconds(1));
        }

        var other = await scenario.NoticeAsync(DemoData.ClientBId);
        var notifier = scenario.Notifier();

        try
        {
            Assert.Equal(new NoticePass(8, 3), await notifier.StartDueAsync(Cancellation));
            await Receiver.WaitForAsync(3);
            Assert.Equal(2, Receiver.At("/slow").Count);
            Assert.Equal(other.Id.ToString(), Assert.Single(Receiver.At("/fast")).Headers["webhook-id"]);

            Assert.Equal(0, (await notifier.StartDueAsync(Cancellation)).Reserved);
            var third = Assert.Single(await scenario.NoticesOfAsync(DemoData.ClientAId), notice => notice.Attempt == 0);

            answering.Release();
            await notifier.WhenIdleAsync();
            Assert.Equal(1, (await PassAsync(notifier)).Reserved);
            Assert.Equal(OutboxStatus.Completed, (await scenario.LoadAsync(third.Id)).Status);
            Assert.Equal(3, Receiver.At("/slow").Count);
        }
        finally
        {
            answering.Release();
        }
    }

    /// <summary>Sends, and then fails as a notifier that stops before recording the result would.</summary>
    private sealed class StoppingAfterSendWebhookSender(IWebhookSender inner) : IWebhookSender
    {
        public async Task<NoticeDelivery> SendAsync(WebhookNotice notice, CancellationToken cancellationToken)
        {
            await inner.SendAsync(notice, cancellationToken);
            throw new InvalidOperationException("The notifier stopped after sending.");
        }
    }
}
