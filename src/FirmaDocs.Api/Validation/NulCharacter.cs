using System.Text.Json;
using FluentValidation;

namespace FirmaDocs.Api.Validation;

/// <summary>
/// The null character (U+0000) is valid in JSON, as "\u0000", but PostgreSQL stores it neither in text nor in jsonb, so
/// a text that carries it would fail when saved. It answers 400 naming the field, before anything is saved (ADR 0011).
/// The RUT, the email, dates and ids never get here: their own parsing already rejects it, and a URL escapes it.
/// </summary>
internal static class NulCharacter
{
    private const char Nul = '\0';
    private const string Rule = "cannot contain the null character (U+0000).";

    public static string MessageFor(string field) => $"'{field}' {Rule}";

    /// <summary>A null text passes: whether the field is required is up to its other rules.</summary>
    public static IRuleBuilderOptions<T, string?> WithoutNul<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(text => text is null || !text.Contains(Nul, StringComparison.Ordinal))
            .WithMessage("'{PropertyName}' " + Rule);

    /// <summary>Whether a JSON value has U+0000 in any string or property name, at any depth.</summary>
    public static bool IsIn(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!.Contains(Nul, StringComparison.Ordinal),
        JsonValueKind.Object => value.EnumerateObject().Any(property => property.Name.Contains(Nul, StringComparison.Ordinal) || IsIn(property.Value)),
        JsonValueKind.Array => value.EnumerateArray().Any(IsIn),
        _ => false,
    };
}
