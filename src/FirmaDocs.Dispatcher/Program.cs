using FirmaDocs.Application.Batches;
using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Housekeeping;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Dispatcher;
using FirmaDocs.Infrastructure.Health;
using FirmaDocs.Infrastructure.Persistence;
using FirmaDocs.Infrastructure.Queue;
using FirmaDocs.Infrastructure.Tenancy;

var builder = Host.CreateApplicationBuilder(args);

// Only what the dispatcher runs (ADR 0002): the outbox relay, the housekeeping, the expiration check and the batch
// finish check (ADR 0025). The client notices are sent by the notifier, its own process (ADR 0021).
// Both checks change each document or batch with its client as the current one, as the worker does (ADR 0008);
// registered before the persistence's closed default.
builder.Services.AddJobTenant();
builder.Services.AddPersistence();
builder.Services.AddJobQueue();
builder.Services.AddScoped<PublishPendingJobs>();
builder.Services.AddScoped<RemoveExpiredRecords>();
builder.Services.AddScoped<ExpireDocument>();
builder.Services.AddScoped<FinishBatch>();
builder.Services.AddSingleton(new ExpirationSettings(
    builder.Configuration.GetValue<TimeSpan?>("Expiration:Interval") ?? ExpirationSettings.DefaultInterval));
builder.Services.AddHostedService<OutboxRelay>();
builder.Services.AddHostedService<Housekeeping>();
builder.Services.AddSingleton(new BatchFinishSettings(
    builder.Configuration.GetValue<TimeSpan?>("BatchFinish:Interval") ?? BatchFinishSettings.DefaultInterval));
builder.Services.AddHostedService<ExpirationCheck>();
builder.Services.AddHostedService<BatchFinishCheck>();

// No HTTP endpoints (ADR 0002): health is reported through a heartbeat file that Docker checks.
builder.Services.AddHealthChecks()
    .AddDatabaseCheck()
    .AddRedisCheck()
    .AddHeartbeatFile();

var host = builder.Build();
host.Run();
