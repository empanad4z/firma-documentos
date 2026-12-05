namespace FirmaDocs.Domain.Documents;

/// <summary>
/// A stored PDF: the original the client sent or, once the document is completed, its signed copy (ADR 0013).
/// Files are immutable: each one is written once, under its own id, and never overwritten.
/// </summary>
/// <param name="Id">Names the file in storage, so a retried write never collides with an orphan of a failed one.</param>
/// <param name="Sha256">SHA-256 of the file, in lowercase hexadecimal.</param>
public sealed record DocumentFile(Guid Id, string Sha256, long Length)
{
    public const int Sha256Length = 64;

    public Guid Id { get; } = Id != Guid.Empty
        ? Id
        : throw new ArgumentException("A file needs an id.", nameof(Id));

    public string Sha256 { get; } = Sha256 is { Length: Sha256Length } && Sha256.All(char.IsAsciiHexDigitLower)
        ? Sha256
        : throw new ArgumentException("A SHA-256 is 64 lowercase hexadecimal characters.", nameof(Sha256));

    public long Length { get; } = Length > 0
        ? Length
        : throw new ArgumentOutOfRangeException(nameof(Length), "A PDF cannot be empty.");
}
