using System.Globalization;
using FirmaDocs.Application.Jobs;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace FirmaDocs.Infrastructure.Queue;

/// <summary>
/// The job queue on Redis Streams (ADR 0005): stream "signing:jobs" with the group "workers". Messages carry only
/// identifiers; the worker reads the current state from PostgreSQL.
/// </summary>
internal sealed partial class RedisStreamsQueue(IConnectionMultiplexer redis, ILogger<RedisStreamsQueue> logger) : IJobQueue
{
    private const string TypeField = "type";
    private const string FormatVersionField = "v";
    private const string JobIdField = "jobId";
    private const string AttemptField = "attempt";
    private const string DocumentIdField = "documentId";
    private const string ClientIdField = "clientId";
    private const string TraceIdField = "traceId";
    private const string SignerIdField = "signerId";

    private IDatabase Database => redis.GetDatabase();

    public async Task EnsureCreatedAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Database.StreamCreateConsumerGroupAsync(RedisQueue.Stream, RedisQueue.Group, StreamPosition.Beginning, createStream: true);
        }
        catch (RedisServerException exception) when (exception.Message.StartsWith("BUSYGROUP", StringComparison.Ordinal))
        {
            // Another process created it first.
        }
    }

    public async Task ConfigureDeduplicationAsync(CancellationToken cancellationToken)
    {
        // Setting the IDMP window clears what Redis remembers, so it is set only when it changed (ADR 0005).
        var info = await Database.StreamInfoAsync(RedisQueue.Stream);
        if (info.IdmpDuration != RedisQueue.IdempotenceSeconds || info.IdmpMaxSize != RedisQueue.IdempotenceMaxIds)
        {
            await Database.StreamConfigureAsync(
                RedisQueue.Stream,
                new StreamConfiguration { IdmpDuration = RedisQueue.IdempotenceSeconds, IdmpMaxSize = RedisQueue.IdempotenceMaxIds });
            LogIdempotenceConfigured(logger, RedisQueue.IdempotenceSeconds, RedisQueue.IdempotenceMaxIds);
        }
    }

    public Task PublishAsync(JobMessage message, CancellationToken cancellationToken) =>
        Database.StreamAddAsync(
            RedisQueue.Stream,
            [
                new(TypeField, message.Type),
                new(FormatVersionField, message.FormatVersion),
                new(JobIdField, message.JobId.ToString()),
                new(AttemptField, message.Attempt),
                new(DocumentIdField, message.DocumentId.ToString()),
                new(ClientIdField, message.ClientId.ToString()),
                new(TraceIdField, message.TraceId ?? string.Empty),
                new(SignerIdField, message.SignerId?.ToString() ?? string.Empty),
            ],
            new StreamIdempotentId(RedisQueue.Producer, $"{message.JobId}:{message.Attempt}"),
            maxLength: null,
            useApproximateMaxLength: false,
            limit: null,
            trimMode: StreamTrimMode.KeepReferences);

    public async Task<IReadOnlyList<QueuedJob>> ReadAsync(string consumer, int count, CancellationToken cancellationToken)
    {
        var entries = await Database.StreamReadGroupAsync(RedisQueue.Stream, RedisQueue.Group, consumer, StreamPosition.NewMessages, count);
        return [.. entries.Select(entry => ToJob(entry, deliveries: 1))];
    }

    public async Task<IReadOnlyList<QueuedJob>> ClaimIdleAsync(string consumer, TimeSpan minIdle, int count, CancellationToken cancellationToken)
    {
        var idleMs = (long)minIdle.TotalMilliseconds;
        var pending = await Database.StreamPendingMessagesAsync(
            RedisQueue.Stream, RedisQueue.Group, count, RedisValue.Null, minId: null, maxId: null, minIdleTimeInMs: idleMs);
        if (pending.Length == 0)
        {
            return [];
        }

        // Only those still idle are claimed: if another worker took one first, its idle time was reset.
        var deliveries = pending.ToDictionary(message => message.MessageId.ToString(), message => message.DeliveryCount + 1);
        var claimed = await Database.StreamClaimAsync(
            RedisQueue.Stream, RedisQueue.Group, consumer, idleMs, [.. pending.Select(message => message.MessageId)]);

        return [.. claimed.Where(entry => !entry.IsNull).Select(entry => ToJob(entry, deliveries[entry.Id.ToString()]))];
    }

    public Task AcknowledgeAsync(string entryId, CancellationToken cancellationToken) =>
        Database.StreamAcknowledgeAndDeleteAsync(RedisQueue.Stream, RedisQueue.Group, StreamTrimMode.Acknowledged, entryId);

    private QueuedJob ToJob(StreamEntry entry, int deliveries)
    {
        var fields = entry.Values.ToDictionary(value => value.Name.ToString(), value => value.Value.ToString());
        var message = TryRead(fields);
        if (message is null)
        {
            LogUnreadableMessage(logger, entry.Id.ToString());
        }

        return new QueuedJob(entry.Id.ToString(), message, deliveries);
    }

    private static JobMessage? TryRead(Dictionary<string, string> fields)
    {
        string Field(string name) => fields.TryGetValue(name, out var value) ? value : string.Empty;

        var valid = int.TryParse(Field(FormatVersionField), CultureInfo.InvariantCulture, out var version)
            & Guid.TryParse(Field(JobIdField), out var jobId)
            & int.TryParse(Field(AttemptField), CultureInfo.InvariantCulture, out var attempt)
            & Guid.TryParse(Field(DocumentIdField), out var documentId)
            & Guid.TryParse(Field(ClientIdField), out var clientId);

        return valid && version == JobMessage.CurrentFormatVersion && Field(TypeField) is { Length: > 0 } type
            ? new JobMessage(
                type,
                version,
                jobId,
                attempt,
                documentId,
                clientId,
                Field(TraceIdField) is { Length: > 0 } traceId ? traceId : null,
                Guid.TryParse(Field(SignerIdField), out var signerId) ? signerId : null)
            : null;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Configured the queue's deduplication window: {Seconds} s and {MaxIds} ids.")]
    private static partial void LogIdempotenceConfigured(ILogger logger, long seconds, long maxIds);

    [LoggerMessage(Level = LogLevel.Error, Message = "Queue message {EntryId} cannot be read; it is acknowledged and dropped.")]
    private static partial void LogUnreadableMessage(ILogger logger, string entryId);
}
