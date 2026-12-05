namespace FirmaDocs.Domain.Documents;

/// <summary>Whether the signers sign one after another or all at once (docs/estados.md, "Cuándo puede actuar").</summary>
public enum SigningOrder
{
    Sequential,
    Parallel,
}
