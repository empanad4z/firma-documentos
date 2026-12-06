using FirmaDocs.Infrastructure.Health;
using FirmaDocs.Infrastructure.Persistence;

var builder = Host.CreateApplicationBuilder(args);

// Only what the notifier runs (ADR 0021): sending the client notices it reads from the outbox, apart from the
// dispatcher, so a failure while calling a client's URL cannot stop the job relay or the expiration check.
// It uses PostgreSQL alone, never Redis. The sending comes with the notices; until then it only reports its health.
builder.Services.AddPersistence();

// No HTTP endpoints (ADR 0021, like the worker and the dispatcher): a heartbeat file that Docker checks.
builder.Services.AddHealthChecks()
    .AddDatabaseCheck()
    .AddHeartbeatFile();

var host = builder.Build();
host.Run();
