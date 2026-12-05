namespace FirmaDocs.Application.Documents;

/// <summary>A stored PDF ready to be sent, named after the document and never after the client's file (ADR 0013).</summary>
public sealed record DocumentPdf(Stream Content, string FileName);
