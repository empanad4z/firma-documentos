using System.Collections.Concurrent;
using FirmaDocs.Application.Jobs;

namespace FirmaDocs.IntegrationTests.Jobs;

/// <summary>
/// A queue without Redis that keeps every publication, including repeats, and can pause before each one. For the
/// tests about who publishes what, where the real queue would hide repeats (ADR 0005).
/// </summary>
internal sealed class RecordingJobQueue : IJobQueue
{
    private readonly ConcurrentQueue<JobMessage> published = new();

    public Hook BeforePublish { get; } = new();

    public IReadOnlyCollection<JobMessage> Published => published;

    public Task EnsureCreatedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task ConfigureDeduplicationAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task PublishAsync(JobMessage message, CancellationToken cancellationToken)
    {
        await BeforePublish.WaitAsync();
        published.Enqueue(message);
    }

    public Task<IReadOnlyList<QueuedJob>> ReadAsync(string consumer, int count, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Only publishing is recorded.");

    public Task<IReadOnlyList<QueuedJob>> ClaimIdleAsync(string consumer, TimeSpan minIdle, int count, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Only publishing is recorded.");

    public Task AcknowledgeAsync(string entryId, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Only publishing is recorded.");
}
