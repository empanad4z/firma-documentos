using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Application.Signing;
using FirmaDocs.Infrastructure.Health;
using FirmaDocs.Infrastructure.Pdf;
using FirmaDocs.Infrastructure.Persistence;
using FirmaDocs.Infrastructure.Queue;
using FirmaDocs.Infrastructure.Signing;
using FirmaDocs.Infrastructure.Storage;
using FirmaDocs.Infrastructure.Tenancy;
using FirmaDocs.Worker;

var builder = Host.CreateApplicationBuilder(args);

// The current client is the one of each message (ADR 0008); registered before the persistence's closed default.
builder.Services.AddJobTenant();
builder.Services.AddPersistence();
builder.Services.AddLocalFileStorage();
builder.Services.AddPdfInspector();
builder.Services.AddSignedCopyGenerator();
builder.Services.AddSimulatedSigningProvider();
builder.Services.AddJobQueue();
builder.Services.AddSingleton(SigningSettings.Default);
builder.Services.AddScoped<PrepareDocument>();
builder.Services.AddScoped<ApplySignature>();
builder.Services.AddScoped<ProcessJob>();
builder.Services.AddSingleton(SigningJobConsumerSettings.From(builder.Configuration));
builder.Services.AddHostedService<SigningJobConsumer>();

// Jobs in progress get up to 25 s to finish, within the 30 s stop_grace_period of docker-compose.yml (ADR 0005).
builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(25));

// No HTTP endpoints (ADR 0002): health is reported through a heartbeat file that Docker checks.
builder.Services.AddHealthChecks()
    .AddDatabaseCheck()
    .AddRedisCheck()
    .AddHeartbeatFile();

var host = builder.Build();
host.Run();
