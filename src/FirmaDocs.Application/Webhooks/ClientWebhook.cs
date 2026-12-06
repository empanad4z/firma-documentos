namespace FirmaDocs.Application.Webhooks;

/// <summary>Where a client receives its notices and the secret that signs them (ADR 0020).</summary>
/// <param name="Secret">Shown to the client in PUT and GET /webhook; never logged.</param>
public sealed record ClientWebhook(Uri Url, string Secret, DateTimeOffset UpdatedAt);
