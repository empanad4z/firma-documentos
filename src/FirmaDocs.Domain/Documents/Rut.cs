using System.Diagnostics.CodeAnalysis;

namespace FirmaDocs.Domain.Documents;

/// <summary>
/// Chilean tax ID (RUT) of a signer: a number and a check digit computed with modulo 11.
/// The API validator and the aggregate use this same rule (ADR 0011). Its normalized form is "12345678-5".
/// </summary>
public sealed record Rut
{
    // Up to 99.999.999: eight digits before the check digit.
    private const int MaxNumber = 99_999_999;

    private Rut(int number, char checkDigit)
    {
        Number = number;
        CheckDigit = checkDigit;
    }

    public int Number { get; }

    public char CheckDigit { get; }

    /// <summary>Accepts "12.345.678-5", "12345678-5" and "123456785"; the check digit K may be lowercase.</summary>
    public static bool TryParse(string? value, [NotNullWhen(true)] out Rut? rut)
    {
        rut = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var compact = value.Trim().Replace(".", string.Empty, StringComparison.Ordinal);
        var hyphen = compact.IndexOf('-', StringComparison.Ordinal);
        var digits = hyphen >= 0 ? compact[..hyphen] : compact[..^1];
        var checkPart = hyphen >= 0 ? compact[(hyphen + 1)..] : compact[^1..];

        if (digits.Length is 0 or > 8 || checkPart.Length != 1 || !digits.All(char.IsAsciiDigit))
        {
            return false;
        }

        var number = int.Parse(digits, System.Globalization.CultureInfo.InvariantCulture);
        var checkDigit = char.ToUpperInvariant(checkPart[0]);
        if (number is < 1 or > MaxNumber || checkDigit != ComputeCheckDigit(number))
        {
            return false;
        }

        rut = new Rut(number, checkDigit);
        return true;
    }

    public static Rut Parse(string value) =>
        TryParse(value, out var rut) ? rut : throw new FormatException("The value is not a valid RUT.");

    public override string ToString() => $"{Number}-{CheckDigit}";

    private static char ComputeCheckDigit(int number)
    {
        // Digits from right to left, multiplied by 2, 3, 4, 5, 6, 7 and again from 2.
        var sum = 0;
        var factor = 2;
        for (var rest = number; rest > 0; rest /= 10)
        {
            sum += rest % 10 * factor;
            factor = factor == 7 ? 2 : factor + 1;
        }

        return (11 - sum % 11) switch
        {
            11 => '0',
            10 => 'K',
            var digit => (char)('0' + digit),
        };
    }
}
