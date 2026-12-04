namespace Nodus.Application.Generations;

/// <summary>Wakes a waiting worker when a generation is queued, so it does not wait for the next poll.</summary>
public sealed class GenerationQueueSignal
{
    private readonly SemaphoreSlim _signal = new(0);

    public void Notify() => _signal.Release();

    /// <summary>Returns when a generation is queued (true) or the timeout passes (false).</summary>
    public Task<bool> WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) =>
        _signal.WaitAsync(timeout, cancellationToken);
}
