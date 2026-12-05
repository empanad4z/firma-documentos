using FirmaDocs.Application.Signing;
using FirmaDocs.Infrastructure.Pdf;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig;

namespace FirmaDocs.IntegrationTests.Documents;

// ADR 0013 and ADR 0014: the signed copy is the original's pages plus a signature page in Liberation Sans.
public sealed class SignedCopyGeneratorTests
{
    private readonly ISignedCopyGenerator generator = new ServiceCollection()
        .AddSignedCopyGenerator()
        .BuildServiceProvider()
        .GetRequiredService<ISignedCopyGenerator>();

    [Fact]
    public void The_signed_copy_keeps_the_original_pages_and_adds_the_signature_page()
    {
        var signedAt = new DateTimeOffset(2026, 12, 5, 15, 30, 0, TimeSpan.Zero);
        var page = new SignaturePage(
            Guid.CreateVersion7(),
            "Contrato de arriendo en Ñuñoa",
            new string('a', 64),
            signedAt.AddSeconds(8),
            [
                new SignaturePageSigner("José Pérez Muñoz", "12345678-5", signedAt, "sim_receipt-1"),
                new SignaturePageSigner("María Núñez", "11111111-1", signedAt.AddMinutes(1), "sim_receipt-2"),
            ]);

        using var copy = generator.Generate(new MemoryStream(TestPdfs.Valid), page);

        using var original = PdfDocument.Open(TestPdfs.Valid);
        using var signed = PdfDocument.Open(copy);
        Assert.Equal(original.NumberOfPages + 1, signed.NumberOfPages);
        for (var number = 1; number <= original.NumberOfPages; number++)
        {
            Assert.Equal(original.GetPage(number).Text, signed.GetPage(number).Text);
        }

        var text = signed.GetPage(signed.NumberOfPages).Text;
        Assert.Contains("Contrato de arriendo en Ñuñoa", text, StringComparison.Ordinal);
        Assert.Contains("José Pérez Muñoz", text, StringComparison.Ordinal);
        Assert.Contains("María Núñez", text, StringComparison.Ordinal);
        Assert.Contains("12345678-5", text, StringComparison.Ordinal);
        Assert.Contains("sim_receipt-2", text, StringComparison.Ordinal);
        Assert.Contains(new string('a', 64), text, StringComparison.Ordinal);
        Assert.Contains("2026-12-05 15:30:00 UTC", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Ten_signers_with_long_names_continue_on_another_page()
    {
        var signers = Enumerable.Range(1, 10)
            .Select(i => new SignaturePageSigner($"Firmante {i} {new string('ñ', 150)}", "12345678-5", DateTimeOffset.UnixEpoch, $"sim_{i}"))
            .ToList();
        var page = new SignaturePage(Guid.CreateVersion7(), new string('T', 200), new string('a', 64), DateTimeOffset.UnixEpoch, signers);

        using var copy = generator.Generate(new MemoryStream(TestPdfs.Valid), page);

        using var signed = PdfDocument.Open(copy);
        using var original = PdfDocument.Open(TestPdfs.Valid);
        Assert.True(signed.NumberOfPages > original.NumberOfPages + 1);
        var text = string.Concat(Enumerable.Range(original.NumberOfPages + 1, signed.NumberOfPages - original.NumberOfPages)
            .Select(number => signed.GetPage(number).Text));
        Assert.Contains("sim_10", text, StringComparison.Ordinal);
    }
}
