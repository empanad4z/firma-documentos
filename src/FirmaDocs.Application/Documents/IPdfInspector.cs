namespace FirmaDocs.Application.Documents;

/// <summary>Checks that a PDF can be signed (ADR 0011, third level of validation).</summary>
public interface IPdfInspector
{
    /// <summary>True if the PDF opens, is not encrypted and has at least one page.</summary>
    bool IsReadable(Stream pdf);
}
