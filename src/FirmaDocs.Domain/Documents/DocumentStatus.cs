namespace FirmaDocs.Domain.Documents;

/// <summary>States of a document (docs/estados.md, "Documento").</summary>
public enum DocumentStatus
{
    Received,
    InProgress,
    Completed,
    Rejected,
    Cancelled,
    Expired,
    Failed,
}
