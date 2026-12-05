namespace FirmaDocs.Domain.Documents;

/// <summary>
/// A stored version of the document's PDF. Versions are immutable: each applied signature adds a new one
/// instead of overwriting the previous file (ADR 0005).
/// </summary>
/// <param name="Revision">1 for the PDF the client sent; each applied signature adds one.</param>
/// <param name="Sha256">SHA-256 of the file, in lowercase hexadecimal.</param>
public sealed record DocumentFile(int Revision, string Sha256, long Length)
{
    public const int Sha256Length = 64;

    public int Revision { get; } = Revision >= 1
        ? Revision
        : throw new ArgumentOutOfRangeException(nameof(Revision), "The first revision is 1.");

    public string Sha256 { get; } = Sha256 is { Length: Sha256Length } && Sha256.All(char.IsAsciiHexDigitLower)
        ? Sha256
        : throw new ArgumentException("A SHA-256 is 64 lowercase hexadecimal characters.", nameof(Sha256));

    public long Length { get; } = Length > 0
        ? Length
        : throw new ArgumentOutOfRangeException(nameof(Length), "A PDF cannot be empty.");
}
