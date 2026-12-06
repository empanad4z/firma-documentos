using System.Diagnostics.CodeAnalysis;

namespace FirmaDocs.Domain.Documents;

/// <summary>
/// Email address of a signer. Only its shape is checked: one "@" between a local part and a domain with a dot, without
/// spaces or control characters. Whether the mailbox exists is out of scope, because no real emails are sent. It is
/// kept in lowercase, so the same address matches in the listings, the mailbox and the idempotency fingerprint however
/// it was written: RFC 5321 lets the local part tell case apart, but in practice no provider does.
/// </summary>
public sealed record Email
{
    // Longest address that fits in an SMTP path (RFC 5321).
    public const int MaxLength = 254;

    private Email(string value) => Value = value;

    public string Value { get; }

    public static bool TryParse(string? value, [NotNullWhen(true)] out Email? email)
    {
        email = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        var at = trimmed.IndexOf('@', StringComparison.Ordinal);
        var domain = at >= 0 ? trimmed[(at + 1)..] : string.Empty;

        var isValid = trimmed.Length <= MaxLength
            && at > 0
            && at == trimmed.LastIndexOf('@')
            && !trimmed.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            && domain.Contains('.', StringComparison.Ordinal)
            && !domain.StartsWith('.')
            && !domain.EndsWith('.');

        if (isValid)
        {
            email = new Email(trimmed.ToLowerInvariant());
        }

        return isValid;
    }

    public static Email Parse(string value) =>
        TryParse(value, out var email) ? email : throw new FormatException("The value is not a valid email address.");

    public override string ToString() => Value;
}
