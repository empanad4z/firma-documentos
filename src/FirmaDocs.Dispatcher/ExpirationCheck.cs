using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Persistence;
using FirmaDocs.Infrastructure.Tenancy;

namespace FirmaDocs.Dispatcher;

/// <summary>
/// The periodic check that expires documents past their date (docs/estados.md, "Vencimiento"). It finds them across
/// every client (ADR 0008, second case) and expires each one in its own scope, with its client as the current one, as
/// the worker does with a message. Public so the tests can run one pass.
/// </summary>
public sealed partial class ExpirationCheck(
    IServiceScopeFactory scopes,
    ExpirationSettings settings,
    TimeProvider time,
    ILogger<ExpirationCheck> logger) : BackgroundService
{
    public const int BatchSize = 100;

    /// <summary>
    /// One pass: expires up to <see cref="BatchSize"/> due documents. A document that changed meanwhile (a signature
    /// started, it was cancelled, or another dispatcher expired it first) is skipped; the next pass looks again.
    /// </summary>
    public async Task<ExpirationPass> ExpireDueAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<ExpiringDocument> due;
        await using (var scope = scopes.CreateAsyncScope())
        {
            due = await scope.ServiceProvider.GetRequiredService<IExpiringDocuments>()
                .FindDueAsync(time.GetUtcNow(), BatchSize, cancellationToken);
        }

        var expired = 0;
        foreach (var document in due)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.SetJobClient(document.ClientId);
                if (await scope.ServiceProvider.GetRequiredService<ExpireDocument>().ExecuteAsync(document.DocumentId, cancellationToken))
                {
                    expired++;
                    LogExpired(logger, document.DocumentId, document.ClientId);
                }
            }
            catch (ConcurrencyConflictException)
            {
                LogChanged(logger, document.DocumentId);
            }
        }

        return new ExpirationPass(due.Count, expired);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(settings.Interval, time);
        do
        {
            try
            {
                ExpirationPass pass;
                do
                {
                    pass = await ExpireDueAsync(stoppingToken);
                }

                // A full batch with progress means more are due: go on without waiting.
                while (pass.Found == BatchSize && pass.Expired > 0);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                LogFailed(logger, exception);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Expired document {DocumentId} of client {ClientId}.")]
    private static partial void LogExpired(ILogger logger, Guid documentId, Guid clientId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Document {DocumentId} changed while expiring it; the next pass looks again.")]
    private static partial void LogChanged(ILogger logger, Guid documentId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The expiration check failed; it runs again in the next interval.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}

/// <param name="Found">Due documents found in this pass.</param>
/// <param name="Expired">How many of them were expired.</param>
public sealed record ExpirationPass(int Found, int Expired);

/// <param name="Interval">How often the check runs: a document can turn EXPIRED up to this long after its date.</param>
public sealed record ExpirationSettings(TimeSpan Interval)
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromMinutes(1);
}
