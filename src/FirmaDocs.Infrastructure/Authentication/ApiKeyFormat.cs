namespace FirmaDocs.Infrastructure.Authentication;

/// <summary>
/// API key format (ADR 0007): the "fdk_" prefix followed by 32 random bytes in base64url, without padding.
/// The prefix lets secret scanners spot a leaked key.
/// </summary>
public static class ApiKeyFormat
{
    public const string Prefix = "fdk_";

    // 32 bytes in base64url without padding take 43 characters.
    public const int Length = 47;

    // The prefix plus the first random characters, enough to tell keys apart in the database.
    public const int DisplayPrefixLength = 10;

    public static bool IsWellFormed(string? key) =>
        key is { Length: Length }
        && key.StartsWith(Prefix, StringComparison.Ordinal)
        && key.AsSpan(Prefix.Length).ContainsAnyExcept(Base64UrlCharacters) is false;

    public static string DisplayPrefix(string key) => key[..DisplayPrefixLength];

    private static readonly System.Buffers.SearchValues<char> Base64UrlCharacters =
        System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_");
}
