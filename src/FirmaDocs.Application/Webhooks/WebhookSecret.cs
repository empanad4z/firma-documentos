using System.Security.Cryptography;

namespace FirmaDocs.Application.Webhooks;

/// <summary>
/// Secret format of Standard Webhooks (ADR 0020): "whsec_" followed by 32 random bytes in base64. The notifier signs
/// with the decoded bytes.
/// </summary>
public static class WebhookSecret
{
    public const string Prefix = "whsec_";

    public static string New() => Prefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
}
