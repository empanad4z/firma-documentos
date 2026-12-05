namespace FirmaDocs.Application.Documents;

/// <summary>Checks that a PDF can be signed (ADR 0011, third level of validation, as ADR 0014 defines it).</summary>
public interface IPdfInspector
{
    /// <summary>True if the PDF opens, is not encrypted, has at least one page and every page can be read.</summary>
    /// <exception cref="IOException">The storage failed while reading: a platform error, which is retried.</exception>
    bool IsReadable(Stream pdf);
}
