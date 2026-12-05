using System.Diagnostics.CodeAnalysis;

namespace FirmaDocs.Domain.Documents;

/// <summary>
/// Email address of a signer. Only its shape is checked: one "@" between a local part and a domain with a dot.
/// Whether the mailbox exists is out of scope, because no real emails are sent.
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
            && !trimmed.Any(char.IsWhiteSpace)
            && domain.Contains('.', StringComparison.Ordinal)
            && !domain.StartsWith('.')
            && !domain.EndsWith('.');

        if (isValid)
        {
            email = new Email(trimmed);
        }

        return isValid;
    }

    public static Email Parse(string value) =>
        TryParse(value, out var email) ? email : throw new FormatException("The value is not a valid email address.");

    public override string ToString() => Value;
}
