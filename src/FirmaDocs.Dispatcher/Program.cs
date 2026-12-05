using FirmaDocs.Infrastructure.Health;
using FirmaDocs.Infrastructure.Persistence;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddPersistence();

// No HTTP endpoints (ADR 0002): health is reported through a heartbeat file that Docker checks.
builder.Services.AddHealthChecks()
    .AddDatabaseCheck()
    .AddHeartbeatFile();

var host = builder.Build();
host.Run();
