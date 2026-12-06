using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;

namespace FirmaDocs.IntegrationTests.Documents;

/// <summary>Requests to the document endpoints as a client sends them, shared by the tests that use the API.</summary>
internal sealed class DocumentApi(HttpClient client)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>POST /documents: the multipart with the PDF in "file" and its data in "document".</summary>
    public async Task<HttpResponseMessage> Send(string apiKey, string documentJson, byte[]? pdf = null, string? idempotencyKey = null)
    {
        var file = new ByteArrayContent(pdf ?? TestPdfs.Valid);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        var form = new MultipartFormDataContent
        {
            { file, "file", "contrato.pdf" },
            { new StringContent(documentJson), "document" },
        };

        var request = new HttpRequestMessage(HttpMethod.Post, "/documents") { Content = form };
        request.Headers.Add("X-Api-Key", apiKey);
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        return await client.SendAsync(request, Cancellation);
    }

    public Task<HttpResponseMessage> Get(string path, string apiKey) => SendWithKey(HttpMethod.Get, path, apiKey);

    public Task<HttpResponseMessage> Post(string path, string apiKey) => SendWithKey(HttpMethod.Post, path, apiKey);

    public Task<HttpResponseMessage> Post(string path, string apiKey, object body, string? idempotencyKey = null) =>
        SendWithKey(HttpMethod.Post, path, apiKey, JsonContent.Create(body), idempotencyKey);

    public Task<HttpResponseMessage> Put(string path, string apiKey, object body) =>
        SendWithKey(HttpMethod.Put, path, apiKey, JsonContent.Create(body));

    /// <summary>A JSON Merge Patch (RFC 7396), sent as written.</summary>
    public Task<HttpResponseMessage> Patch(string path, string apiKey, string json) =>
        SendWithKey(HttpMethod.Patch, path, apiKey, new StringContent(json, Encoding.UTF8, "application/merge-patch+json"));

    public Task<HttpResponseMessage> Delete(string path, string apiKey) => SendWithKey(HttpMethod.Delete, path, apiKey);

    public static async Task<JsonNode> Json(HttpResponseMessage response) =>
        JsonNode.Parse(await response.Content.ReadAsStringAsync(Cancellation))
        ?? throw new InvalidOperationException("Empty response.");

    /// <param name="spaced">
    /// The same document written differently: other spacing, field order and key order inside the metadata, and the
    /// expiration in another time zone. A retry written so must get the same idempotency fingerprint (ADR 0015).
    /// </param>
    public static string DocumentJson(
        string title = "Contrato laboral",
        string signingOrder = "SEQUENTIAL",
        string expiresAt = "2099-12-31T23:59:00-03:00",
        string metadata = """{"employeeId":"E-42","area":"Ventas","contract":{"months":6,"type":"fijo"}}""",
        string? signers = null,
        bool spaced = false)
    {
        signers ??= """[{"rut":"11.111.111-1","name":"Trabajador","email":"trabajador@example.com","position":1},{"rut":"12.345.678-5","name":"RR. HH.","email":"rrhh@example.com","position":2}]""";
        if (spaced)
        {
            return $$"""
                {
                  "signers": {{signers}},
                  "metadata": { "contract": { "type": "fijo", "months": 6 }, "area": "Ventas",  "employeeId": "E-42" },
                  "expiresAt": "2100-01-01T02:59:00Z",
                  "signingOrder": "{{signingOrder}}",
                  "documentType": "Contrato",
                  "description": "Contrato a plazo fijo",
                  "title": "{{title}}"
                }
                """;
        }

        return $$"""{"title":"{{title}}","description":"Contrato a plazo fijo","documentType":"Contrato","metadata":{{metadata}},"signingOrder":"{{signingOrder}}","expiresAt":"{{expiresAt}}","signers":{{signers}}}""";
    }

    private Task<HttpResponseMessage> SendWithKey(
        HttpMethod method, string path, string apiKey, HttpContent? content = null, string? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(method, path) { Content = content };
        request.Headers.Add("X-Api-Key", apiKey);
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        return client.SendAsync(request, Cancellation);
    }
}
