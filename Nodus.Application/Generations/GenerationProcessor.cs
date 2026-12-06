using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nodus.Application.Interfaces;
using Nodus.Domain;
using Nodus.Domain.Entities;
using Nodus.Domain.Enums;

namespace Nodus.Application.Generations;

/// <summary>
/// Runs queued generations: takes one, calls the AI and saves the tree or the error.
/// Every status change is a conditional UPDATE, so a cancel, a timeout, a restart and two workers
/// can never overwrite each other's final status.
/// </summary>
public sealed class GenerationProcessor(
    IAppDbContext db,
    IAiGenerationClient aiClient,
    IOptions<GenerationOptions> options,
    TimeProvider time,
    ILogger<GenerationProcessor> logger)
{
    // Safe to show to the user.
    public const string TimeoutError = "The generation took too long. Please try again.";
    public const string UnexpectedError = "Something went wrong while generating the roadmap. Please try again.";
    public const string InterruptedError = "The generation was interrupted by a server error. Please try again.";

    private readonly GenerationOptions _options = options.Value;

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>Takes the oldest queued generation and runs it to the end. False if the queue is empty.</summary>
    public async Task<bool> ProcessNextAsync(CancellationToken stoppingToken)
    {
        var generation = await ClaimNextAsync(stoppingToken);
        if (generation is null)
            return false;

        await RunAsync(generation, stoppingToken);
        return true;
    }

    /// <summary>
    /// Fails generations left in Generating that started before <paramref name="startedBefore"/>:
    /// a running one always ends within the timeout, so these were left by a crash of some server instance.
    /// </summary>
    public async Task<int> FailInterruptedAsync(DateTime startedBefore, CancellationToken cancellationToken)
    {
        var now = Now;
        var failed = await db.Generations
            .Where(g => g.Status == GenerationStatus.Generating && g.StartedAt < startedBefore)
            .ExecuteUpdateAsync(s => s
                .SetProperty(g => g.Status, GenerationStatus.Failed)
                .SetProperty(g => g.Error, InterruptedError)
                .SetProperty(g => g.FinishedAt, now),
                cancellationToken);

        if (failed > 0)
            logger.LogWarning("{Count} interrupted generation(s) marked as failed", failed);

        return failed;
    }

    private async Task<Generation?> ClaimNextAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            var nextId = await db.Generations
                .Where(g => g.Status == GenerationStatus.Queued)
                .OrderBy(g => g.CreatedAt)
                .Select(g => (Guid?)g.Id)
                .FirstOrDefaultAsync(cancellationToken);

            if (nextId is null)
                return null;

            var now = Now;
            var claimed = await db.Generations
                .Where(g => g.Id == nextId && g.Status == GenerationStatus.Queued)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(g => g.Status, GenerationStatus.Generating)
                    .SetProperty(g => g.StartedAt, now),
                    cancellationToken);

            // Taken: read it even if the server is stopping now, so RunAsync can put it back in the queue.
            if (claimed == 1)
                return await db.Generations.AsNoTracking().SingleAsync(g => g.Id == nextId, CancellationToken.None);

            // Another worker or a cancel got there first: take the next one.
        }
    }

    private async Task RunAsync(Generation generation, CancellationToken stoppingToken)
    {
        using var cancelled = new CancellationTokenSource();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(_options.TimeoutSeconds), time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, cancelled.Token, timeout.Token);

        try
        {
            // Cancelled between the claim and now: the AI is not called.
            if (!await IsGeneratingAsync(generation.Id, linked.Token))
                return;

            logger.LogInformation("Generation {GenerationId} started", generation.Id);

            var result = await GenerateWatchingStatusAsync(generation, cancelled, linked.Token);

            await CompleteAsync(generation, result);
        }
        catch (Exception) when (linked.IsCancellationRequested)
        {
            // Whatever the AI client threw, the reason is ours. A stop wins: the generation runs again after the restart.
            if (stoppingToken.IsCancellationRequested)
                await RequeueAsync(generation.Id);
            else if (cancelled.IsCancellationRequested)
                logger.LogInformation("Generation {GenerationId} stopped: it is no longer Generating (cancelled)", generation.Id);
            else
                await FailAsync(generation.Id, TimeoutError);
        }
        catch (AiGenerationException ex)
        {
            // Already logged by the AI client; its message is safe to show.
            await FailAsync(generation.Id, ex.Message);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Generation {GenerationId} failed unexpectedly", generation.Id);
            await FailAsync(generation.Id, UnexpectedError);
        }
    }

    private async Task<AiGenerationResult> GenerateWatchingStatusAsync(
        Generation generation, CancellationTokenSource cancelled, CancellationToken cancellationToken)
    {
        using var stopWatching = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var watch = WatchStatusAsync(generation.Id, cancelled, stopWatching.Token);

        try
        {
            if (_options.DebugDelaySeconds > 0)
                await Task.Delay(TimeSpan.FromSeconds(_options.DebugDelaySeconds), time, cancellationToken);

            var request = AiRoadmapMapper.ToRequest(generation.GoalPrompt, generation.KnowledgeLevel, generation.HoursPerWeek)
                with { RequestId = generation.Id };

            return await aiClient.GenerateAsync(request, cancellationToken);
        }
        finally
        {
            // The watch uses the same DbContext, so it ends before anything else is saved.
            await stopWatching.CancelAsync();
            await watch;
        }
    }

    /// <summary>
    /// A cancel can come to any server instance and only changes the status in the database. So while the AI call
    /// runs, its status is read again every <see cref="GenerationOptions.CancelCheckSeconds"/>, and the call is
    /// stopped once the generation is no longer Generating: no AI tokens are spent on a cancelled generation.
    /// </summary>
    private async Task WatchStatusAsync(Guid generationId, CancellationTokenSource cancelled, CancellationToken stopToken)
    {
        var interval = TimeSpan.FromSeconds(_options.CancelCheckSeconds);
        while (!stopToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(interval, time, stopToken);
                if (!await IsGeneratingAsync(generationId, stopToken))
                {
                    await cancelled.CancelAsync();
                    return;
                }
            }
            catch (OperationCanceledException) when (stopToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // For example the database is briefly unavailable: the next check tries again.
                logger.LogWarning(ex, "Could not check the status of generation {GenerationId}", generationId);
            }
        }
    }

    private async Task CompleteAsync(Generation generation, AiGenerationResult result)
    {
        var roadmap = AiRoadmapMapper.ToEntity(
            result.Draft, generation.UserId, generation.GoalPrompt, generation.KnowledgeLevel, generation.HoursPerWeek);
        var model = result.Model is null ? null : Truncate(result.Model, FieldLimits.ModelName);
        var inputTokens = ToInt(result.Usage.InputTokens);
        var outputTokens = ToInt(result.Usage.OutputTokens);
        var now = Now;

        // The tree and Completed are saved together, and only if the generation is still Generating
        // (not cancelled meanwhile). The work is done, so a stop does not interrupt the save.
        await using var transaction = await db.BeginTransactionAsync(CancellationToken.None);

        db.Roadmaps.Add(roadmap);
        await db.SaveChangesAsync(CancellationToken.None);

        var completed = await db.Generations
            .Where(g => g.Id == generation.Id && g.Status == GenerationStatus.Generating)
            .ExecuteUpdateAsync(s => s
                .SetProperty(g => g.Status, GenerationStatus.Completed)
                .SetProperty(g => g.RoadmapId, roadmap.Id)
                .SetProperty(g => g.FinishedAt, now)
                .SetProperty(g => g.Model, model)
                .SetProperty(g => g.InputTokens, inputTokens)
                .SetProperty(g => g.OutputTokens, outputTokens),
                CancellationToken.None);

        if (completed == 0)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            logger.LogInformation("Generation {GenerationId} was cancelled before its tree was saved", generation.Id);
            return;
        }

        await transaction.CommitAsync(CancellationToken.None);

        logger.LogInformation(
            "Generation {GenerationId} completed: roadmap {RoadmapId}, {Nodes} nodes, model {Model}, warnings: {Warnings}",
            generation.Id, roadmap.Id, roadmap.Nodes.Count, model, result.Warnings);
    }

    private async Task FailAsync(Guid generationId, string error)
    {
        var now = Now;
        var message = Truncate(error, FieldLimits.GenerationError);
        var failed = await db.Generations
            .Where(g => g.Id == generationId && g.Status == GenerationStatus.Generating)
            .ExecuteUpdateAsync(s => s
                .SetProperty(g => g.Status, GenerationStatus.Failed)
                .SetProperty(g => g.Error, message)
                .SetProperty(g => g.FinishedAt, now),
                CancellationToken.None);

        if (failed == 1)
            logger.LogWarning("Generation {GenerationId} failed: {Error}", generationId, message);
    }

    private async Task RequeueAsync(Guid generationId)
    {
        var requeued = await db.Generations
            .Where(g => g.Id == generationId && g.Status == GenerationStatus.Generating)
            .ExecuteUpdateAsync(s => s
                .SetProperty(g => g.Status, GenerationStatus.Queued)
                .SetProperty(g => g.StartedAt, (DateTime?)null),
                CancellationToken.None);

        if (requeued == 1)
            logger.LogInformation("Generation {GenerationId} put back in the queue: the server is stopping", generationId);
    }

    private Task<bool> IsGeneratingAsync(Guid generationId, CancellationToken cancellationToken) =>
        db.Generations.AnyAsync(g => g.Id == generationId && g.Status == GenerationStatus.Generating, cancellationToken);

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    private static int ToInt(long value) => (int)Math.Clamp(value, 0, int.MaxValue);
}
