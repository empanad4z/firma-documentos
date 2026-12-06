namespace FirmaDocs.Domain.Clients;

/// <summary>A company that sends documents for signature. Its data is isolated from other clients (ADR 0008).</summary>
public sealed class Client
{
    public const int NameMaxLength = 200;

    /// <summary>Longest notice URL, counted on its escaped form (ADR 0020).</summary>
    public const int WebhookUrlMaxLength = 2000;

    /// <summary>"whsec_" and 32 bytes in base64 take 50 characters; the column leaves room for a longer format.</summary>
    public const int WebhookSecretMaxLength = 100;

    public Client(Guid id, string name, DateTimeOffset createdAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(name.Length, NameMaxLength, nameof(name));

        Id = id;
        Name = name;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Where the client receives its notices; null when it has none (ADR 0020).</summary>
    public Uri? WebhookUrl { get; private set; }

    /// <summary>
    /// Signs the notices (Standard Webhooks). Stored in clear because signing needs it, and never logged (ADR 0020).
    /// </summary>
    public string? WebhookSecret { get; private set; }

    public DateTimeOffset? WebhookUpdatedAt { get; private set; }

    /// <summary>
    /// An absolute http or https URL, without user, password or fragment, of up to <see cref="WebhookUrlMaxLength"/>
    /// characters (ADR 0020). Where it points is checked when sending, not here (ADR 0022).
    /// </summary>
    public static bool IsValidWebhookUrl(Uri? url) =>
        url is { IsAbsoluteUri: true }
        && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps)
        && url.Host.Length > 0
        && url.UserInfo.Length == 0
        && !url.OriginalString.Contains('#', StringComparison.Ordinal)
        && url.AbsoluteUri.Length <= WebhookUrlMaxLength;

    /// <summary>
    /// Registers or changes the notice URL. The secret is kept when the URL changes, so the client's verification
    /// keeps working; <paramref name="newSecret"/> is used only for the first URL (ADR 0020).
    /// </summary>
    public void SetWebhook(Uri url, string newSecret, DateTimeOffset now)
    {
        if (!IsValidWebhookUrl(url))
        {
            throw new ArgumentException("The notice URL must be absolute, http or https, without user or fragment.", nameof(url));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(newSecret);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(newSecret.Length, WebhookSecretMaxLength, nameof(newSecret));

        WebhookUrl = url;
        WebhookSecret ??= newSecret;
        WebhookUpdatedAt = now;
    }

    /// <summary>Stops the notices. The secret goes with the URL, so a URL registered later gets a new one (ADR 0020).</summary>
    public void RemoveWebhook()
    {
        WebhookUrl = null;
        WebhookSecret = null;
        WebhookUpdatedAt = null;
    }
}
