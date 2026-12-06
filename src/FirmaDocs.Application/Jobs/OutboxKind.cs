namespace FirmaDocs.Application.Jobs;

/// <summary>What an outbox message is for (ADR 0004).</summary>
public enum OutboxKind
{
    /// <summary>Work for the worker: the dispatcher publishes it in the Redis queue (ADR 0005).</summary>
    Job,

    /// <summary>A notice for the client's URL: the notifier sends it, without Redis (ADR 0020, ADR 0021).</summary>
    Notice,
}
