using FirmaDocs.Application.Documents;
using FirmaDocs.Infrastructure.Pdf;
using Microsoft.Extensions.DependencyInjection;

namespace FirmaDocs.IntegrationTests.Documents;

// ADR 0014: what the worker considers a readable PDF.
public sealed class PdfInspectorTests
{
    private readonly IPdfInspector inspector = new ServiceCollection()
        .AddLogging()
        .AddPdfInspector()
        .BuildServiceProvider()
        .GetRequiredService<IPdfInspector>();

    [Fact]
    public void A_valid_PDF_is_readable() => Assert.True(IsReadable(TestPdfs.Valid));

    public static TheoryData<string> Unreadable =>
    [
        nameof(TestPdfs.Truncated),
        nameof(TestPdfs.Garbage),
        nameof(TestPdfs.EncryptedWithPassword),
        nameof(TestPdfs.EncryptedWithoutPassword),
        nameof(TestPdfs.WithoutPages),
    ];

    [Theory]
    [MemberData(nameof(Unreadable))]
    public void A_broken_encrypted_or_empty_PDF_is_unreadable(string pdf)
    {
        var content = pdf switch
        {
            nameof(TestPdfs.Truncated) => TestPdfs.Truncated,
            nameof(TestPdfs.Garbage) => TestPdfs.Garbage,
            nameof(TestPdfs.EncryptedWithPassword) => TestPdfs.EncryptedWithPassword,
            nameof(TestPdfs.EncryptedWithoutPassword) => TestPdfs.EncryptedWithoutPassword,
            _ => TestPdfs.WithoutPages(),
        };

        Assert.False(IsReadable(content));
    }

    private bool IsReadable(byte[] content)
    {
        using var stream = new MemoryStream(content);
        return inspector.IsReadable(stream);
    }
}
