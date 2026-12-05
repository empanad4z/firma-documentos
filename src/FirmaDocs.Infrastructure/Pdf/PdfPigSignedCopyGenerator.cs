using System.Globalization;
using FirmaDocs.Application.Signing;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Writer;

namespace FirmaDocs.Infrastructure.Pdf;

/// <summary>
/// Copies every page of the original and appends a signature page, written with Liberation Sans so names with
/// accents and "ñ" print as they are (ADR 0014). The original's pages are copied, never interpreted.
/// </summary>
internal sealed class PdfPigSignedCopyGenerator : ISignedCopyGenerator
{
    private const double Margin = 56;
    private const double TitleSize = 16;
    private const double HeadingSize = 11;
    private const double TextSize = 10;
    private const double LineSpacing = 1.45;

    private static readonly byte[] RegularFont = Fonts.Read("LiberationSans-Regular.ttf");
    private static readonly byte[] BoldFont = Fonts.Read("LiberationSans-Bold.ttf");

    public Stream Generate(Stream original, SignaturePage page)
    {
        byte[] content;
        using (var buffer = new MemoryStream())
        {
            original.CopyTo(buffer);
            content = buffer.ToArray();
        }

        var builder = new PdfDocumentBuilder();
        using (var document = PdfDocument.Open(content))
        {
            for (var number = 1; number <= document.NumberOfPages; number++)
            {
                builder.AddPage(document, number);
            }

            new SignaturePageWriter(builder).Write(page);

            // The copied pages read from the original until the new file is built.
            return new MemoryStream(builder.Build(), writable: false);
        }
    }

    private sealed class SignaturePageWriter(PdfDocumentBuilder builder)
    {
        private readonly PdfDocumentBuilder.AddedFont regular = builder.AddTrueTypeFont(RegularFont);
        private readonly PdfDocumentBuilder.AddedFont bold = builder.AddTrueTypeFont(BoldFont);
        private PdfPageBuilder current = null!;
        private double y;

        public void Write(SignaturePage page)
        {
            NewPage();
            Line("Hoja de firmas", bold, TitleSize);
            Space();
            Field("Documento", page.Title);
            Field("Identificador", page.DocumentId.ToString());
            Field("SHA-256 del original", page.OriginalSha256);
            Field("Completado", Format(page.CompletedAt));
            Space();
            Line($"Firmantes ({page.Signers.Count})", bold, HeadingSize);

            foreach (var signer in page.Signers)
            {
                // A signer's block is never split between two pages.
                EnsureRoom(lines: 5);
                Space();
                Line(signer.Name, bold, TextSize);
                Field("RUT", signer.Rut);
                Field("Firmó", Format(signer.SignedAt));
                Field("Comprobante", signer.Receipt);
            }

            Space();
            Line("Cada firma se aplicó sobre el SHA-256 del documento original, que no se modifica.", regular, TextSize - 1);
        }

        private void Field(string label, string value) => Line($"{label}: {value}", regular, TextSize);

        private void Line(string text, PdfDocumentBuilder.AddedFont font, double size)
        {
            foreach (var line in Wrap(text, font, size))
            {
                EnsureRoom(lines: 1, size);
                y -= size * LineSpacing;
                current.AddText(line, size, new PdfPoint(Margin, y), font);
            }
        }

        private void Space() => y -= TextSize * 0.8;

        private void EnsureRoom(int lines, double size = TextSize)
        {
            if (y - (lines * size * LineSpacing) < Margin)
            {
                NewPage();
            }
        }

        private void NewPage()
        {
            current = builder.AddPage(PageSize.A4);
            y = current.PageSize.Height - Margin;
        }

        // Splits by words to fit the page width; a word longer than the line, such as a receipt, is split by characters.
        private List<string> Wrap(string text, PdfDocumentBuilder.AddedFont font, double size)
        {
            var maxWidth = current.PageSize.Width - (2 * Margin);
            var lines = new List<string>();
            var line = string.Empty;
            foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = line.Length == 0 ? word : $"{line} {word}";
                if (Width(candidate, font, size) <= maxWidth)
                {
                    line = candidate;
                    continue;
                }

                if (line.Length > 0)
                {
                    lines.Add(line);
                }

                line = word;
                while (Width(line, font, size) > maxWidth)
                {
                    var fit = line.Length - 1;
                    while (fit > 1 && Width(line[..fit], font, size) > maxWidth)
                    {
                        fit--;
                    }

                    lines.Add(line[..fit]);
                    line = line[fit..];
                }
            }

            if (line.Length > 0)
            {
                lines.Add(line);
            }

            return lines;
        }

        private double Width(string text, PdfDocumentBuilder.AddedFont font, double size)
        {
            var letters = current.MeasureText(text, size, new PdfPoint(0, 0), font);
            return letters.Count == 0 ? 0 : letters[^1].EndBaseLine.X - letters[0].StartBaseLine.X;
        }

        private static string Format(DateTimeOffset moment) =>
            moment.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);
    }

    private static class Fonts
    {
        // Embedded with their OFL license (Pdf/Fonts/OFL.txt), so the worker image needs no fonts installed.
        public static byte[] Read(string name)
        {
            using var stream = typeof(Fonts).Assembly.GetManifestResourceStream($"FirmaDocs.Infrastructure.Pdf.Fonts.{name}")
                ?? throw new InvalidOperationException($"The font {name} is not embedded.");
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }
    }
}
