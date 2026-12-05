using System.Text;

namespace FirmaDocs.IntegrationTests.Documents;

/// <summary>PDFs for the tests: the fixtures in Fixtures/ (see its README) and broken ones built from them.</summary>
internal static class TestPdfs
{
    public static byte[] Valid => Fixture("valid.pdf");

    public static byte[] EncryptedWithPassword => Fixture("encrypted-with-password.pdf");

    public static byte[] EncryptedWithoutPassword => Fixture("encrypted-without-password.pdf");

    public static byte[] Truncated => Valid[..(Valid.Length / 2)];

    public static byte[] Garbage => [.. "%PDF-1.7\n"u8, .. Enumerable.Range(0, 2048).Select(i => (byte)(i * 31 % 251))];

    /// <summary>A well-formed PDF whose page tree is empty.</summary>
    public static byte[] WithoutPages()
    {
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [] /Count 0 >>",
        ];

        var pdf = new StringBuilder("%PDF-1.7\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        var xref = pdf.Length;
        pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            pdf.Append($"{offset:D10} 00000 n \n");
        }

        pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
}
