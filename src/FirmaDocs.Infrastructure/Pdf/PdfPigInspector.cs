using FirmaDocs.Application.Documents;
using Microsoft.Extensions.Logging;
using UglyToad.PdfPig;

namespace FirmaDocs.Infrastructure.Pdf;

/// <summary>
/// A PDF is readable if PdfPig opens it, it is not encrypted, it has at least one page and PdfPig can read each
/// page (ADR 0014). Each page is read because the signed copy copies every page of the original.
/// </summary>
internal sealed partial class PdfPigInspector(ILogger<PdfPigInspector> logger) : IPdfInspector
{
    public bool IsReadable(Stream pdf)
    {
        // The whole file is read first, so an I/O error of the volume propagates as a platform error and is retried,
        // while any error interpreting the bytes means the PDF is unreadable. A PDF has at most 10 MB (ADR 0013).
        byte[] content;
        using (var buffer = new MemoryStream())
        {
            pdf.CopyTo(buffer);
            content = buffer.ToArray();
        }

        try
        {
            using var document = PdfDocument.Open(content);

            // Even one that opens without a password: copying its pages would drop its restrictions (ADR 0014).
            if (document.IsEncrypted)
            {
                LogUnreadable(logger, "it is encrypted");
                return false;
            }

            if (document.NumberOfPages < 1)
            {
                LogUnreadable(logger, "it has no pages");
                return false;
            }

            for (var number = 1; number <= document.NumberOfPages; number++)
            {
                _ = document.GetPage(number);
            }

            return true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The client's file is not trusted: any parsing error makes it unreadable, never a worker failure.
            LogUnreadable(logger, exception.GetType().Name);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The PDF is unreadable: {Reason}.")]
    private static partial void LogUnreadable(ILogger logger, string reason);
}
