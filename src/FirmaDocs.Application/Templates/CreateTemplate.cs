using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FirmaDocs.Application.Actors;
using FirmaDocs.Application.Idempotency;
using FirmaDocs.Application.Persistence;
using FirmaDocs.Domain.Templates;

namespace FirmaDocs.Application.Templates;

/// <summary>
/// A client saves a reusable flow template (requirement "3. Flujos y firmantes", ADR 0023). It accepts an
/// Idempotency-Key, like every operation that creates (ADR 0015).
/// </summary>
public sealed class CreateTemplate(
    ITemplateRepository templates,
    IIdempotencyStore idempotencyKeys,
    IUnitOfWork unitOfWork,
    ICurrentActor currentActor,
    TimeProvider time)
{
    public const string Operation = "templates.create";

    /// <summary>A retry with the same key gets the same answer at least during this time (ADR 0015).</summary>
    public static readonly TimeSpan IdempotencyRetention = TimeSpan.FromHours(24);

    /// <param name="idempotencyKey">The request's Idempotency-Key header, if any (ADR 0015).</param>
    public async Task<CreateTemplateResult> ExecuteAsync(
        TemplateDefinition definition, Guid? idempotencyKey, CancellationToken cancellationToken)
    {
        var client = currentActor.RequireClient();

        // The parsed definition, not the raw body: a retry with other spacing or field order is the same request.
        var fingerprint = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(definition))));
        if (idempotencyKey is { } key
            && await PreviousAnswer(client.Id, key, fingerprint, cancellationToken) is { } previous)
        {
            return previous;
        }

        var now = time.GetUtcNow();
        var template = FlowTemplate.Create(Guid.CreateVersion7(now), definition, client, now);
        var created = TemplateView.Of(template);

        templates.Add(template);
        if (idempotencyKey is { } newKey)
        {
            idempotencyKeys.Add(new IdempotencyRecord(
                client.Id, newKey, Operation, fingerprint, JsonSerializer.Serialize(created), now, now + IdempotencyRetention));
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (IdempotencyKeyTakenException) when (idempotencyKey is { } takenKey)
        {
            // A request with the same key was being processed at the same time and saved first: answer as it did.
            return await PreviousAnswer(client.Id, takenKey, fingerprint, cancellationToken)
                ?? throw new InvalidOperationException("The idempotency key was taken but cannot be found.");
        }

        return CreateTemplateResult.Created(created);
    }

    private async Task<CreateTemplateResult?> PreviousAnswer(
        Guid clientId, Guid key, string fingerprint, CancellationToken cancellationToken)
    {
        var record = await idempotencyKeys.FindAsync(clientId, key, cancellationToken);
        if (record is null)
        {
            return null;
        }

        return record.Operation == Operation && record.Fingerprint == fingerprint
            ? CreateTemplateResult.Created(JsonSerializer.Deserialize<TemplateView>(record.Response)!)
            : CreateTemplateResult.IdempotencyKeyReused;
    }
}

public sealed record CreateTemplateResult
{
    private CreateTemplateResult(TemplateView? template) => Template = template;

    /// <summary>Created now, or earlier by a request with the same idempotency key and content.</summary>
    public TemplateView? Template { get; }

    /// <summary>The idempotency key was already used for a different request (422, ADR 0015).</summary>
    public bool IsIdempotencyKeyReused => Template is null;

    public static CreateTemplateResult IdempotencyKeyReused { get; } = new(template: null);

    public static CreateTemplateResult Created(TemplateView template) => new(template);
}
