namespace Nodus.Application.Generations;

/// <summary>Wakes a waiting worker when a generation is queued, so it does not wait for the next poll.</summary>
public sealed class GenerationQueueSignal
{
    private readonly SemaphoreSlim _signal = new(0);

    public void Notify() => _signal.Release();

    /// <summary>Returns when a generation is queued or the timeout passes.</summary>
    public Task WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) =>
        _signal.WaitAsync(timeout, cancellationToken);
}
