using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nodus.Application.Generations;

namespace Nodus.Infrastructure.Generations;

/// <summary>
/// Runs the generation queue (the Generations table) in the background: <see cref="GenerationOptions.WorkerCount"/>
/// loops take generations one by one; a loop with nothing to do waits for a new generation or the poll interval.
/// </summary>
public sealed class GenerationWorker(
    IServiceScopeFactory scopeFactory,
    GenerationQueueSignal queueSignal,
    IOptions<GenerationOptions> options,
    TimeProvider time,
    ILogger<GenerationWorker> logger) : BackgroundService
{
    private readonly GenerationOptions _options = options.Value;
    private TimeSpan PollInterval => TimeSpan.FromSeconds(_options.PollIntervalSeconds);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Nothing is failed on start: a Generating row may belong to another server instance that is running it.
        // Generations of a crashed instance are failed by the clean-up loop once they are older than the timeout.
        var loops = Enumerable.Range(0, _options.WorkerCount).Select(_ => RunLoopAsync(stoppingToken)).ToList();
        loops.Add(CleanUpLoopAsync(stoppingToken));
        await Task.WhenAll(loops);
    }

    private async Task RunLoopAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                bool processed;
                await using (var scope = scopeFactory.CreateAsyncScope())
                {
                    processed = await scope.ServiceProvider.GetRequiredService<GenerationProcessor>()
                        .ProcessNextAsync(stoppingToken);
                }

                if (!processed)
                    await queueSignal.WaitAsync(PollInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // For example the database is unavailable: try again later, never stop the server.
                logger.LogError(ex, "Generation worker error; retrying in {Seconds} s", _options.PollIntervalSeconds);
                await DelayAsync(PollInterval, stoppingToken);
            }
        }
    }

    // A generation runs at most TimeoutSeconds, so one still Generating well after that was abandoned
    // (for example its final save failed). This keeps the user from being blocked by it forever.
    private async Task CleanUpLoopAsync(CancellationToken stoppingToken)
    {
        var abandonedAfter = TimeSpan.FromSeconds(_options.TimeoutSeconds) + TimeSpan.FromMinutes(1);
        while (await DelayAsync(PollInterval, stoppingToken))
            await FailInterruptedAsync(time.GetUtcNow().UtcDateTime - abandonedAfter, stoppingToken);
    }

    private async Task FailInterruptedAsync(DateTime startedBefore, CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<GenerationProcessor>()
                .FailInterruptedAsync(startedBefore, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not fail interrupted generations; the next check retries");
        }
    }

    /// <summary>False when the server is stopping.</summary>
    private async Task<bool> DelayAsync(TimeSpan delay, CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(delay, time, stoppingToken);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
