using System.Collections.Concurrent;

namespace Nodus.Application.Generations;

/// <summary>
/// Stops the AI call of a generation the user cancelled. In memory, so it works for one server instance,
/// like the migrations on start; with more instances the cancel still wins, the AI call just runs to its end.
/// </summary>
public sealed class GenerationCancellation
{
    // The sources have no timers, so they hold nothing that needs Dispose; skipping it avoids
    // ObjectDisposedException when a cancel and the end of the generation happen at the same moment.
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _running = new();

    public CancellationToken Track(Guid generationId)
    {
        var source = new CancellationTokenSource();
        _running[generationId] = source;
        return source.Token;
    }

    public void Untrack(Guid generationId) => _running.TryRemove(generationId, out _);

    public void Cancel(Guid generationId)
    {
        if (_running.TryGetValue(generationId, out var source))
            source.Cancel();
    }
}
