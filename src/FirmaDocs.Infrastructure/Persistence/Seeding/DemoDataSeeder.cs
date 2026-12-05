using FirmaDocs.Domain.Clients;
using FirmaDocs.Domain.Support;
using FirmaDocs.Infrastructure.Authentication;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.Infrastructure.Persistence.Seeding;

/// <summary>
/// Idempotent initial load run by the migrations bundle through UseSeeding (ADR 0012): creates the demo clients and
/// support agents that are missing and registers their keys. If a demo key changes in the environment, the new key
/// is added and the owner's previous keys are revoked.
/// </summary>
public sealed class DemoDataSeeder(SeedOptions options, TimeProvider timeProvider, TextWriter? output = null)
{
    public void Seed(DbContext context)
    {
        if (!options.Enabled)
        {
            output?.WriteLine("Seed: disabled.");
            return;
        }

        var keys = ValidatedKeys();
        var now = timeProvider.GetUtcNow();

        var clients = context.Set<Client>();
        var created = 0;
        foreach (var (id, name) in new[] { (DemoData.ClientAId, DemoData.ClientAName), (DemoData.ClientBId, DemoData.ClientBName) })
        {
            if (clients.Find(id) is null)
            {
                clients.Add(new Client(id, name, now));
                created++;
            }
        }

        var agents = context.Set<SupportAgent>();
        foreach (var (id, name, email) in new[]
        {
            (DemoData.Support1Id, DemoData.Support1Name, DemoData.Support1Email),
            (DemoData.Support2Id, DemoData.Support2Name, DemoData.Support2Email),
        })
        {
            if (agents.Find(id) is null)
            {
                agents.Add(new SupportAgent(id, name, email, now));
                created++;
            }
        }

        var added = 0;
        var revoked = 0;
        foreach (var demoKey in keys)
        {
            var (wasAdded, revokedCount) = RegisterKey(context.Set<ApiKey>(), demoKey, now);
            added += wasAdded ? 1 : 0;
            revoked += revokedCount;
        }

        context.SaveChanges();
        output?.WriteLine($"Seed: {created} owners created, {added} API keys added, {revoked} revoked.");
    }

    public Task SeedAsync(DbContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Seed(context);
        return Task.CompletedTask;
    }

    private static (bool Added, int Revoked) RegisterKey(DbSet<ApiKey> apiKeys, DemoKey demoKey, DateTimeOffset now)
    {
        var hash = ApiKeyHasher.Hash(demoKey.Key);
        var existing = apiKeys.SingleOrDefault(key => key.KeyHash == hash);

        if (existing is not null && (existing.ClientId ?? existing.SupportAgentId) != demoKey.OwnerId)
        {
            throw new InvalidOperationException($"Seed: the key for {demoKey.Setting} already belongs to another owner.");
        }

        if (existing is { IsRevoked: true })
        {
            // A revoked key never comes back: the environment must provide a new one.
            throw new InvalidOperationException($"Seed: the key for {demoKey.Setting} was revoked; configure a new one.");
        }

        var previousKeys = apiKeys
            .Where(key => (key.ClientId == demoKey.OwnerId || key.SupportAgentId == demoKey.OwnerId) && key.RevokedAt == null)
            .Where(key => key.KeyHash != hash)
            .ToList();
        previousKeys.ForEach(key => key.Revoke(now));

        if (existing is null)
        {
            apiKeys.Add(demoKey.IsClient
                ? ApiKey.ForClient(demoKey.OwnerId, demoKey.Key, now)
                : ApiKey.ForSupportAgent(demoKey.OwnerId, demoKey.Key, now));
        }

        return (existing is null, previousKeys.Count);
    }

    private List<DemoKey> ValidatedKeys()
    {
        var keys = new List<DemoKey>
        {
            new("Seed:ApiKeys:ClientA", options.ApiKeys.ClientA, DemoData.ClientAId, IsClient: true),
            new("Seed:ApiKeys:ClientB", options.ApiKeys.ClientB, DemoData.ClientBId, IsClient: true),
            new("Seed:ApiKeys:Support1", options.ApiKeys.Support1, DemoData.Support1Id, IsClient: false),
            new("Seed:ApiKeys:Support2", options.ApiKeys.Support2, DemoData.Support2Id, IsClient: false),
        };

        // The message names the settings, never the values: keys must not reach the logs (ADR 0007).
        var invalid = keys.Where(key => !ApiKeyFormat.IsWellFormed(key.Key)).Select(key => key.Setting).ToList();
        if (invalid.Count > 0)
        {
            throw new InvalidOperationException(
                $"Seed: {string.Join(", ", invalid)} must be '{ApiKeyFormat.Prefix}' followed by 43 base64url characters.");
        }

        if (keys.Select(key => key.Key).Distinct(StringComparer.Ordinal).Count() != keys.Count)
        {
            throw new InvalidOperationException("Seed: every demo key must be different.");
        }

        return keys;
    }

    private sealed record DemoKey(string Setting, string? RawKey, Guid OwnerId, bool IsClient)
    {
        public string Key => RawKey ?? string.Empty;
    }
}
