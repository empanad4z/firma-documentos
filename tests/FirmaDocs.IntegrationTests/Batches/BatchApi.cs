using System.Net.Http.Headers;

namespace FirmaDocs.IntegrationTests.Batches;

/// <summary>POST /batches as a client sends it: the "batch" part with the documents and one part per PDF.</summary>
internal static class BatchApi
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <param name="documents">The JSON array of documents, each naming its PDF's part in "file".</param>
    /// <param name="pdfs">The parts with the PDFs, by name.</param>
    public static Task<HttpResponseMessage> SendBatch(
        this HttpClient client, string apiKey, string documents, IReadOnlyDictionary<string, byte[]> pdfs, string? idempotencyKey = null)
    {
        var form = new MultipartFormDataContent { { new StringContent($$"""{"documents":{{documents}}}"""), "batch" } };
        foreach (var (name, pdf) in pdfs)
        {
            var file = new ByteArrayContent(pdf);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            form.Add(file, name, $"{name}.pdf");
        }

        var request = new HttpRequestMessage(HttpMethod.Post, "/batches") { Content = form };
        request.Headers.Add("X-Api-Key", apiKey);
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        return client.SendAsync(request, Cancellation);
    }

    /// <summary>A valid document of the batch, with its PDF in the part <paramref name="file"/>.</summary>
    public static string Document(string file, string title = "Finiquito", string rut = "11.111.111-1") =>
        $$"""{"file":"{{file}}","title":"{{title}}","signingOrder":"PARALLEL","signers":[{"rut":"{{rut}}","name":"Juan Rojas","email":"juan@example.com"}]}""";
}
