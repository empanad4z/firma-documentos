using System.Net;
using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Dispatcher;
using FirmaDocs.IntegrationTests.Documents;
using Microsoft.Extensions.DependencyInjection;
using static FirmaDocs.IntegrationTests.Documents.DocumentApi;
using static FirmaDocs.IntegrationTests.Documents.TestSystem;

namespace FirmaDocs.IntegrationTests.Jobs;

// docs/estados.md, "Vencimiento": the dispatcher expires the RECEIVED and IN_PROGRESS documents past their date, of
// every client (ADR 0008, second case), never a FAILED one, and only once no signature is in progress.
public sealed class ExpirationCheckTests(PostgresFixture postgres) : IAsyncLifetime
{
    private TestSystem system = null!;

    private ExpirationCheck Check => system.Worker.GetRequiredService<ExpirationCheck>();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        // The dispatcher's services for the check, next to the worker's.
        system = new TestSystem(postgres, "expiration", services => services
            .AddScoped<ExpireDocument>()
            .AddSingleton(new ExpirationSettings(ExpirationSettings.DefaultInterval))
            .AddSingleton<ExpirationCheck>());
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => system.DisposeAsync();

    [Fact]
    public async Task Expires_the_received_and_in_progress_documents_past_their_date_of_every_client()
    {
        var keys = system.Keys;
        var inAnHour = ExpiresIn(TimeSpan.FromHours(1));
        var (received, _) = await system.ReceiveAsync(keys.ClientA, DocumentJson(expiresAt: inAnHour));
        var (inProgress, _) = await system.PreparedAsync(keys.ClientA, DocumentJson(expiresAt: inAnHour));
        var (otherClient, _) = await system.ReceiveAsync(keys.ClientB, DocumentJson(expiresAt: inAnHour));
        var (later, _) = await system.ReceiveAsync(keys.ClientA, DocumentJson(expiresAt: ExpiresIn(TimeSpan.FromHours(3))));
        var (failed, _) = await system.ReceiveAsync(keys.ClientA, DocumentJson(expiresAt: inAnHour), TestPdfs.EncryptedWithPassword);
        await system.RunJobAsync(failed);

        system.Clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));

        Assert.Equal(new ExpirationPass(Found: 3, Expired: 3), await Check.ExpireDueAsync(Cancellation));
        var expired = await system.DocumentAsync(received);
        Assert.Equal("EXPIRED", Status(expired));
        var entry = expired["history"]!.AsArray()[^1]!;
        Assert.Equal(
            ("DOCUMENT_EXPIRED", "RECEIVED", "SYSTEM"),
            (entry["event"]!.GetValue<string>(), entry["fromStatus"]!.GetValue<string>(), entry["actorType"]!.GetValue<string>()));
        Assert.Equal("EXPIRED", Status(await system.DocumentAsync(inProgress)));
        Assert.Equal("EXPIRED", Status(await system.DocumentAsync(otherClient, keys.ClientB)));
        Assert.Equal("RECEIVED", Status(await system.DocumentAsync(later)));
        Assert.Equal("FAILED", Status(await system.DocumentAsync(failed)));

        Assert.Equal(new ExpirationPass(Found: 0, Expired: 0), await Check.ExpireDueAsync(Cancellation));
    }

    // "Vencer con una firma en curso": the signature is applied, and the document expires after it.
    [Fact]
    public async Task A_signature_in_progress_delays_the_expiration_until_it_is_applied()
    {
        var (id, signers) = await system.PreparedAsync(
            system.Keys.ClientA,
            DocumentJson(signingOrder: "PARALLEL", expiresAt: ExpiresIn(TimeSpan.FromHours(1))));
        var token = await system.TokenAsync(id, signers[0]);
        Assert.Equal(HttpStatusCode.Accepted, (await system.AsSigner(HttpMethod.Post, "/signer/sign", token)).StatusCode);
        system.Clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));

        Assert.Equal(new ExpirationPass(Found: 0, Expired: 0), await Check.ExpireDueAsync(Cancellation));
        Assert.Equal("IN_PROGRESS", Status(await system.DocumentAsync(id)));

        Assert.Equal(JobOutcome.Completed, await system.RunJobAsync(id, signers[0]));
        Assert.Equal(new ExpirationPass(Found: 1, Expired: 1), await Check.ExpireDueAsync(Cancellation));
        var document = await system.DocumentAsync(id);
        Assert.Equal("EXPIRED", Status(document));
        Assert.Equal(["SIGNED", "PENDING"], SignerStatuses(document));
    }

    private string ExpiresIn(TimeSpan span) => system.Clock.GetUtcNow().Add(span).ToString("O");
}
