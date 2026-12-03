using Microsoft.EntityFrameworkCore;
using Nodus.Application.Exceptions;
using Nodus.Application.Interfaces;
using Nodus.Domain.Entities;
using Nodus.Domain.Enums;

namespace Nodus.Application.Generations;

/// <summary>
/// Reads and cancels a user's generations. The background worker runs them.
/// </summary>
public class GenerationService(IAppDbContext db, GenerationCancellation generationCancellation, TimeProvider time)
{
    public async Task<GenerationDto> GetAsync(Guid generationId, Guid userId, CancellationToken cancellationToken = default)
    {
        var generation = await FindOwnAsync(generationId, userId, cancellationToken);
        return GenerationDto.FromEntity(generation);
    }

    /// <summary>The user's Queued or Generating generations, newest first. At most one today (unique index).</summary>
    public async Task<List<GenerationDto>> GetActiveAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var generations = await db.Generations
            .AsNoTracking()
            .Where(g => g.UserId == userId
                && (g.Status == GenerationStatus.Queued || g.Status == GenerationStatus.Generating))
            .OrderByDescending(g => g.CreatedAt)
            .ToListAsync(cancellationToken);

        return generations.Select(GenerationDto.FromEntity).ToList();
    }

    /// <summary>
    /// Cancels a Queued or Generating generation. Returns the generation with its status after the call:
    /// if the worker finished it between the check and the update, that final status is returned.
    /// </summary>
    public async Task<GenerationDto> CancelAsync(Guid generationId, Guid userId, CancellationToken cancellationToken = default)
    {
        var generation = await FindOwnAsync(generationId, userId, cancellationToken);
        if (IsFinal(generation.Status))
            throw new ConflictException($"The generation is already {generation.Status}.");

        // Atomic: the worker saves the tree only while the status is still Generating, so exactly one of them wins.
        var now = time.GetUtcNow().UtcDateTime;
        var cancelled = await db.Generations
            .Where(g => g.Id == generationId
                && (g.Status == GenerationStatus.Queued || g.Status == GenerationStatus.Generating))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(g => g.Status, GenerationStatus.Cancelled)
                .SetProperty(g => g.FinishedAt, now),
                cancellationToken);

        // Stops the AI call if a worker is running it now.
        if (cancelled == 1)
            generationCancellation.Cancel(generationId);

        return GenerationDto.FromEntity(await FindOwnAsync(generationId, userId, cancellationToken));
    }

    private async Task<Generation> FindOwnAsync(Guid generationId, Guid userId, CancellationToken cancellationToken)
    {
        // Another user's generation is reported as missing, so its id reveals nothing.
        return await db.Generations
            .AsNoTracking()
            .FirstOrDefaultAsync(g => g.Id == generationId && g.UserId == userId, cancellationToken)
            ?? throw new NotFoundException("Generation not found.");
    }

    private static bool IsFinal(GenerationStatus status) =>
        status is GenerationStatus.Completed or GenerationStatus.Failed or GenerationStatus.Cancelled;
}
