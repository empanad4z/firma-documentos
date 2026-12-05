namespace FirmaDocs.Domain.Documents;

/// <summary>States of a signer (docs/estados.md, "Firmante").</summary>
public enum SignerStatus
{
    Waiting,
    Pending,
    Signing,
    Signed,
    Failed,
    Rejected,
    Replaced,
    Interrupted,
}
