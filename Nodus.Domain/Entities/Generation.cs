using Nodus.Domain.Enums;

namespace Nodus.Domain.Entities;

/// <summary>
/// One roadmap generation request, processed in the background. Its Id is the generationId of the API.
/// </summary>
public class Generation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }

    // What the user asked for: the background worker needs nothing else to run it.
    public string GoalPrompt { get; set; } = string.Empty;
    public KnowledgeLevel KnowledgeLevel { get; set; }
    public int HoursPerWeek { get; set; }

    public GenerationStatus Status { get; set; } = GenerationStatus.Queued;

    /// <summary>Safe to show to the user; set when <see cref="Status"/> is Failed.</summary>
    public string? Error { get; set; }

    /// <summary>Set when <see cref="Status"/> is Completed; null again if the roadmap is deleted.</summary>
    public Guid? RoadmapId { get; set; }

    // Reported by the AI service, for limits and cost tracking.
    public string? Model { get; set; }
    public int? InputTokens { get; set; }
    public int? OutputTokens { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
}
