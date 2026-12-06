using FirmaDocs.Application.Jobs;
using FirmaDocs.Application.Notices;
using FirmaDocs.Infrastructure.Persistence.Seeding;
using FirmaDocs.Infrastructure.Webhooks;
using static FirmaDocs.IntegrationTests.Notices.NoticeScenario;

namespace FirmaDocs.IntegrationTests.Notices;

// ADR 0022: a notice to an address in an internal network is never sent and fails at once, without retries, whether
// the URL has the address or a name that resolves to it; a public address is not rejected.
public sealed class DestinationGuardTests(PostgresFixture postgres) : IAsyncLifetime
{
    private NoticeScenario scenario = null!;

    public async ValueTask InitializeAsync() => scenario = await NoticeScenario.StartAsync(postgres);

    public ValueTask DisposeAsync() => scenario.DisposeAsync();

    // {port} is the receiver's, which listens at 127.0.0.1: a rejected loopback address would otherwise reach it.
    [Theory]
    [InlineData("http://127.0.0.1:{port}/a")]
    [InlineData("http://localhost:{port}/a")]
    [InlineData("http://[::ffff:127.0.0.1]:{port}/a")]
    [InlineData("http://[::1]:{port}/a")]
    [InlineData("http://10.0.0.1/a")]
    [InlineData("http://172.16.0.1/a")]
    [InlineData("http://192.168.1.1/a")]
    [InlineData("http://169.254.169.254/latest/meta-data")]
    [InlineData("http://100.64.0.1/a")]
    [InlineData("http://224.0.0.1/a")]
    [InlineData("http://0.0.0.0:{port}/a")]
    [InlineData("http://[fc00::1]/a")]
    [InlineData("http://[fe80::1]/a")]
    public async Task A_destination_in_an_internal_network_fails_without_retries(string url)
    {
        await scenario.SetWebhookAsync(DemoData.ClientAId, new Uri(url.Replace("{port}", scenario.Receiver.BaseAddress.Port.ToString(), StringComparison.Ordinal)));
        var notice = await scenario.NoticeAsync(DemoData.ClientAId);

        Assert.Equal(1, (await PassAsync(scenario.Notifier(allowPrivateNetworks: false))).Reserved);

        var stored = await scenario.LoadAsync(notice.Id);
        Assert.Equal((OutboxStatus.Failed, 1, NoticeErrors.RejectedDestination), (stored.Status, stored.Attempt, stored.LastError));
        Assert.Empty(scenario.Receiver.Received);
    }

    // 192.0.2.1 is reserved for documentation (RFC 5737) and nobody answers there: the attempt fails for the network
    // or the time limit, and is retried on the schedule.
    [Fact]
    public async Task A_public_address_is_not_rejected()
    {
        await scenario.SetWebhookAsync(DemoData.ClientAId, new Uri("http://192.0.2.1/a"));
        var notice = await scenario.NoticeAsync(DemoData.ClientAId);
        var notifier = scenario.Notifier(sender: new WebhookSenderSettings(TimeSpan.FromMilliseconds(500)), allowPrivateNetworks: false);

        Assert.Equal(1, (await PassAsync(notifier)).Reserved);

        var stored = await scenario.LoadAsync(notice.Id);
        Assert.Equal((OutboxStatus.Pending, 1), (stored.Status, stored.Attempt));
        Assert.NotEqual(NoticeErrors.RejectedDestination, stored.LastError);
    }

    // The receiver at 127.0.0.1 is reached only when the setting allows internal networks, as in the demo compose.
    [Fact]
    public async Task Allowing_private_networks_reaches_the_receiver()
    {
        await scenario.SetWebhookAsync(DemoData.ClientAId, scenario.Receiver.Url("/a"));
        var notice = await scenario.NoticeAsync(DemoData.ClientAId);

        Assert.Equal(1, (await PassAsync(scenario.Notifier(allowPrivateNetworks: true))).Reserved);

        Assert.Equal(OutboxStatus.Completed, (await scenario.LoadAsync(notice.Id)).Status);
        Assert.Single(scenario.Receiver.At("/a"));
    }
}
