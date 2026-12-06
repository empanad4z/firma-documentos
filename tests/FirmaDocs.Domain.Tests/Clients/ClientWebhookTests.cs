using FirmaDocs.Domain.Clients;

namespace FirmaDocs.Domain.Tests.Clients;

// ADR 0020: one notice URL per client, with a secret kept while the URL changes and removed with it.
public class ClientWebhookTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_first_url_takes_the_new_secret()
    {
        var client = NewClient();

        client.SetWebhook(new Uri("https://erp.example.com/notices"), "whsec_first", Now);

        Assert.Equal(new Uri("https://erp.example.com/notices"), client.WebhookUrl);
        Assert.Equal("whsec_first", client.WebhookSecret);
        Assert.Equal(Now, client.WebhookUpdatedAt);
    }

    [Fact]
    public void Changing_the_url_keeps_the_secret()
    {
        var client = NewClient();
        client.SetWebhook(new Uri("https://erp.example.com/notices"), "whsec_first", Now);

        client.SetWebhook(new Uri("https://erp.example.com/v2/notices"), "whsec_second", Now.AddHours(1));

        Assert.Equal(new Uri("https://erp.example.com/v2/notices"), client.WebhookUrl);
        Assert.Equal("whsec_first", client.WebhookSecret);
        Assert.Equal(Now.AddHours(1), client.WebhookUpdatedAt);
    }

    [Fact]
    public void Removing_the_webhook_removes_the_secret_so_the_next_url_gets_a_new_one()
    {
        var client = NewClient();
        client.SetWebhook(new Uri("https://erp.example.com/notices"), "whsec_first", Now);

        client.RemoveWebhook();

        Assert.Null(client.WebhookUrl);
        Assert.Null(client.WebhookSecret);
        Assert.Null(client.WebhookUpdatedAt);

        client.SetWebhook(new Uri("https://erp.example.com/notices"), "whsec_second", Now.AddHours(1));
        Assert.Equal("whsec_second", client.WebhookSecret);
    }

    [Theory]
    [InlineData("http://erp.example.com/notices")]
    [InlineData("https://erp.example.com:8443/notices?source=firmadocs")]
    [InlineData("http://10.0.0.1/notices")]
    public void Accepts_absolute_http_and_https_urls(string url) =>
        Assert.True(Client.IsValidWebhookUrl(new Uri(url)));

    [Theory]
    [InlineData("ftp://erp.example.com/notices")]
    [InlineData("file:///etc/passwd")]
    [InlineData("https://user:password@erp.example.com/notices")]
    [InlineData("https://erp.example.com/notices#fragment")]
    [InlineData("https://erp.example.com/notices#")]
    public void Rejects_other_schemes_credentials_and_fragments(string url)
    {
        Assert.False(Client.IsValidWebhookUrl(new Uri(url)));
        Assert.Throws<ArgumentException>(() => NewClient().SetWebhook(new Uri(url), "whsec_first", Now));
    }

    [Fact]
    public void Rejects_a_relative_url() =>
        Assert.False(Client.IsValidWebhookUrl(new Uri("notices", UriKind.Relative)));

    [Fact]
    public void Rejects_a_url_longer_than_2000_characters()
    {
        var prefix = "https://erp.example.com/";
        Assert.True(Client.IsValidWebhookUrl(new Uri(prefix + new string('a', Client.WebhookUrlMaxLength - prefix.Length))));
        Assert.False(Client.IsValidWebhookUrl(new Uri(prefix + new string('a', Client.WebhookUrlMaxLength - prefix.Length + 1))));
    }

    private static Client NewClient() => new(Guid.NewGuid(), "Empresa Demo A", Now);
}
