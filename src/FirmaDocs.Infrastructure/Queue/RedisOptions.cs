namespace FirmaDocs.Infrastructure.Queue;

/// <summary>The stream and group of the job queue (ADR 0005), and how long Redis remembers published jobs.</summary>
public static class RedisQueue
{
    public const string ConnectionStringName = "Redis";
    public const string Stream = "signing:jobs";
    public const string Group = "workers";

    /// <summary>Producer id of the dispatcher's publications, the "pid" of IDMP.</summary>
    public const string Producer = "outbox-relay";

    /// <summary>The deduplication window is widened from Redis's default (ADR 0005).</summary>
    public const long IdempotenceSeconds = 3600;

    public const long IdempotenceMaxIds = 10_000;
}
