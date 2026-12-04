using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Nodus.Application.Exceptions;
using Nodus.Application.Interfaces;
using Nodus.Domain;
using Nodus.Domain.Entities;
using Nodus.Domain.Enums;

namespace Nodus.Application.Generations;

/// <summary>
/// Creates, reads and cancels a user's generations. The background worker runs them.
/// </summary>
public class GenerationService(
    IAppDbContext db,
    GenerationQueueSignal queueSignal,
    TimeProvider time,
    IOptions<GenerationOptions> options)
{
    private readonly GenerationOptions _options = options.Value;
    private const string ActiveGenerationConflict =
        "You already have a roadmap generation in progress. Wait for it to finish or cancel it.";

    /// <summary>
    /// Queues a roadmap generation and returns at once; a background worker runs it.
    /// One active generation per user: a second one (or a double tap) is a conflict.
    /// </summary>
    public async Task<GenerationDto> CreateAsync(
        Guid userId,
        string? goalPrompt,
        KnowledgeLevel? knowledgeLevel,
        int? hoursPerWeek,
        CancellationToken cancellationToken = default)
    {
        var goal = goalPrompt?.Trim();
        if (string.IsNullOrEmpty(goal))
            throw new ValidationException("Goal cannot be empty");
        if (goal.Length > FieldLimits.GoalPrompt)
            throw new ValidationException($"Goal cannot exceed {FieldLimits.GoalPrompt} characters");
        if (knowledgeLevel is not { } level || !Enum.IsDefined(level))
            throw new ValidationException("Knowledge level must be Beginner, Intermediate or Advanced");
        if (hoursPerWeek is not (>= FieldLimits.MinHoursPerWeek and <= FieldLimits.MaxHoursPerWeek))
            throw new ValidationException(
                $"Hours per week must be between {FieldLimits.MinHoursPerWeek} and {FieldLimits.MaxHoursPerWeek}");

        // The usual case is answered without a failed insert; the unique index below covers the race.
        if (await HasActiveAsync(userId, cancellationToken))
            throw new ConflictException(ActiveGenerationConflict);

        var now = time.GetUtcNow().UtcDateTime;
        var utcDayStart = now.Date;
        var utcDayEnd = utcDayStart.AddDays(1);

        var userDailyCount = await db.Generations.CountAsync(
            g => g.UserId == userId && g.CreatedAt >= utcDayStart && g.CreatedAt < utcDayEnd,
            cancellationToken);
        if (userDailyCount >= _options.DailyLimitPerUser)
            throw new TooManyRequestsException(
                $"Daily generation limit reached ({_options.DailyLimitPerUser} per day). Try again tomorrow.");

        var globalDailyCount = await db.Generations.CountAsync(
            g => g.CreatedAt >= utcDayStart && g.CreatedAt < utcDayEnd,
            cancellationToken);
        if (globalDailyCount >= _options.GlobalDailyLimit)
            throw new TooManyRequestsException(
                "Global daily generation limit reached. Try again tomorrow.");

        // PostgreSQL keeps microseconds: cut the rest, so this response and every later GET show the same createdAt.
        var generation = new Generation
        {
            UserId = userId,
            GoalPrompt = goal,
            KnowledgeLevel = level,
            HoursPerWeek = hoursPerWeek.Value,
            Status = GenerationStatus.Queued,
            CreatedAt = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond))
        };
        db.Generations.Add(generation);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Two requests at the same moment: the unique index let only one in. Checking the state instead of
            // the database error code works the same on PostgreSQL and SQLite.
            if (await HasActiveAsync(userId, CancellationToken.None))
                throw new ConflictException(ActiveGenerationConflict);
            throw;
        }

        queueSignal.Notify();
        return GenerationDto.FromEntity(generation);
    }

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
        // A worker running it, on any server instance, sees the new status and stops its AI call.
        await db.Generations
            .Where(g => g.Id == generationId
                && (g.Status == GenerationStatus.Queued || g.Status == GenerationStatus.Generating))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(g => g.Status, GenerationStatus.Cancelled)
                .SetProperty(g => g.FinishedAt, now),
                cancellationToken);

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

    private Task<bool> HasActiveAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Generations.AnyAsync(g => g.UserId == userId
            && (g.Status == GenerationStatus.Queued || g.Status == GenerationStatus.Generating), cancellationToken);

    private static bool IsFinal(GenerationStatus status) =>
        status is GenerationStatus.Completed or GenerationStatus.Failed or GenerationStatus.Cancelled;
}
