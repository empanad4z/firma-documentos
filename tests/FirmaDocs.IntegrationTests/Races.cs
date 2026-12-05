using Microsoft.Extensions.DependencyInjection;

namespace FirmaDocs.IntegrationTests;

// Tools to make a race happen in the same order on every run: a decorated service calls a Hook at a chosen point,
// and the test arms it with a Checkpoint (pause there until released) or a Rendezvous (wait for the others).
// Every wait has a time limit, so a broken race fails the test instead of hanging it.

/// <summary>A point inside a decorated service where a test can pause the code. Does nothing until armed.</summary>
internal sealed class Hook
{
    public Func<Task>? Pause { get; set; }

    public Task WaitAsync() => Pause?.Invoke() ?? Task.CompletedTask;

    /// <summary>For synchronous methods, such as <c>IDemoMailbox.Add</c> or <c>IPdfInspector.IsReadable</c>.</summary>
    public void Wait() => WaitAsync().GetAwaiter().GetResult();
}

/// <summary>Stops whoever passes until the test releases it; the test awaits <see cref="Reached"/> to know it is there.</summary>
internal sealed class Checkpoint
{
    private readonly TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Reached => reached.Task.WaitAsync(Races.Timeout, TestContext.Current.CancellationToken);

    public Task PassAsync()
    {
        reached.TrySetResult();
        return released.Task.WaitAsync(Races.Timeout);
    }

    public void Release() => released.TrySetResult();
}

/// <summary>Holds each arrival until all the participants arrive, so all of them have read the same state.</summary>
internal sealed class Rendezvous(int participants)
{
    private readonly TaskCompletionSource all = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int arrived;

    public Task ArriveAsync()
    {
        if (Interlocked.Increment(ref arrived) == participants)
        {
            all.TrySetResult();
        }

        return all.Task.WaitAsync(Races.Timeout);
    }
}

internal static class Races
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Wraps the last registration of <typeparamref name="TService"/>, keeping its lifetime. The original is built from
    /// its registration, so it works with the internal implementations of Infrastructure.
    /// </summary>
    public static IServiceCollection Decorate<TService>(this IServiceCollection services, Func<TService, TService> decorate)
        where TService : class
    {
        var original = services.Last(descriptor => descriptor.ServiceType == typeof(TService));
        services.Remove(original);
        services.Add(ServiceDescriptor.Describe(
            typeof(TService),
            provider => decorate((TService)Create(provider, original)),
            original.Lifetime));
        return services;
    }

    /// <summary>
    /// Awaits every task and returns, in order, its result or the exception it threw. When it threw, the result is
    /// the default value, so check the error first.
    /// </summary>
    public static async Task<IReadOnlyList<(T? Result, Exception? Error)>> Settle<T>(params Task<T>[] tasks)
    {
        var settled = new List<(T?, Exception?)>();
        foreach (var task in tasks)
        {
            try
            {
                settled.Add((await task, null));
            }
            catch (Exception exception)
            {
                settled.Add((default, exception));
            }
        }

        return settled;
    }

    private static object Create(IServiceProvider provider, ServiceDescriptor descriptor) =>
        descriptor.ImplementationInstance
        ?? descriptor.ImplementationFactory?.Invoke(provider)
        ?? ActivatorUtilities.CreateInstance(provider, descriptor.ImplementationType!);
}
