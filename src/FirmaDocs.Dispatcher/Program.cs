using FirmaDocs.Application.Housekeeping;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Dispatcher;
using FirmaDocs.Infrastructure.Health;
using FirmaDocs.Infrastructure.Persistence;
using FirmaDocs.Infrastructure.Queue;

var builder = Host.CreateApplicationBuilder(args);

// Only what the dispatcher runs (ADR 0002): the outbox relay and the housekeeping. Notices and expirations come later.
builder.Services.AddPersistence();
builder.Services.AddJobQueue();
builder.Services.AddScoped<PublishPendingJobs>();
builder.Services.AddScoped<RemoveExpiredRecords>();
builder.Services.AddHostedService<OutboxRelay>();
builder.Services.AddHostedService<Housekeeping>();

// No HTTP endpoints (ADR 0002): health is reported through a heartbeat file that Docker checks.
builder.Services.AddHealthChecks()
    .AddDatabaseCheck()
    .AddRedisCheck()
    .AddHeartbeatFile();

var host = builder.Build();
host.Run();
