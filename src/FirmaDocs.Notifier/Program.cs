using FirmaDocs.Application.Notices;
using FirmaDocs.Infrastructure.Health;
using FirmaDocs.Infrastructure.Persistence;
using FirmaDocs.Infrastructure.Webhooks;
using FirmaDocs.Notifier;

var builder = Host.CreateApplicationBuilder(args);

// Only what the notifier runs (ADR 0021): sending the client notices it reads from the outbox, apart from the
// dispatcher, so a failure while calling a client's URL cannot stop the job relay or the expiration check.
// It uses PostgreSQL alone, never Redis. Notices and clients have no tenant filter, so it needs no current client.
builder.Services.AddPersistence();
builder.Services.AddWebhookSender();
builder.Services.AddScoped<ReserveDueNotices>();
builder.Services.AddScoped<DeliverNotice>();
builder.Services.AddSingleton(NoticeRelaySettings.From(builder.Configuration));
builder.Services.AddHostedService<NoticeRelay>();

// No HTTP endpoints (ADR 0021, like the worker and the dispatcher): a heartbeat file that Docker checks.
builder.Services.AddHealthChecks()
    .AddDatabaseCheck()
    .AddHeartbeatFile();

var host = builder.Build();
host.Run();
