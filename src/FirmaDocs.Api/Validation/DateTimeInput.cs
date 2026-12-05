using System.Globalization;
using System.Text.RegularExpressions;

namespace FirmaDocs.Api.Validation;

/// <summary>Dates and times the API receives, in ISO 8601.</summary>
internal static partial class DateTimeInput
{
    public const string Example = "2026-12-31T23:59:00-03:00";

    /// <summary>Accepts only dates with an explicit offset or "Z": without one, the moment would depend on the server.</summary>
    public static bool TryParse(string? value, out DateTimeOffset moment)
    {
        moment = default;
        return value is not null
            && ExplicitOffset().IsMatch(value)
            && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out moment);
    }

    [GeneratedRegex(@"(Z|[+-]\d{2}:\d{2})$", RegexOptions.IgnoreCase)]
    private static partial Regex ExplicitOffset();
}
