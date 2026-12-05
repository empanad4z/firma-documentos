namespace FirmaDocs.Domain.Documents;

/// <summary>Descriptive data the client sends with the PDF.</summary>
/// <param name="Metadata">Free JSON object for the client's own data, stored as jsonb.</param>
public sealed record DocumentDetails(string Title, string? Description, string? DocumentType, string? Metadata);
