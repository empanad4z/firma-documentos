using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace FirmaDocs.Application.Documents;

/// <summary>
/// Signer token format (ADR 0007): the "fds_" prefix followed by 32 random bytes in base64url, without padding.
/// Only its SHA-256 is stored; a fast hash is enough for a 256-bit random value.
/// </summary>
public static class SignerToken
{
    public const string Prefix = "fds_";

    // 32 bytes in base64url without padding take 43 characters.
    public const int Length = 47;

    public static NewSignerToken New()
    {
        var value = Prefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        return new NewSignerToken(value, Hash(value));
    }

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    public static bool IsWellFormed(string? token) =>
        token is { Length: Length }
        && token.StartsWith(Prefix, StringComparison.Ordinal)
        && token.AsSpan(Prefix.Length).ContainsAnyExcept(Base64UrlCharacters) is false;

    private static readonly System.Buffers.SearchValues<char> Base64UrlCharacters =
        System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_");
}

/// <param name="Value">The token in clear: it goes only to the response and to the demo mailbox, never to the logs.</param>
public sealed record NewSignerToken(string Value, byte[] Hash);
