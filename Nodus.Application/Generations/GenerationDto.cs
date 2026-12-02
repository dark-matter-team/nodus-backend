using Nodus.Domain.Entities;
using Nodus.Domain.Enums;

namespace Nodus.Application.Generations;

/// <summary>
/// The Generation model of the API, the same in every response. The model name and token counts are not returned.
/// </summary>
public record GenerationDto(
    Guid GenerationId,
    string GoalPrompt,
    KnowledgeLevel KnowledgeLevel,
    int HoursPerWeek,
    GenerationStatus Status,
    Guid? RoadmapId,
    string? Error,
    DateTime CreatedAt,
    DateTime? StartedAt,
    DateTime? FinishedAt)
{
    public static GenerationDto FromEntity(Generation generation) => new(
        generation.Id,
        generation.GoalPrompt,
        generation.KnowledgeLevel,
        generation.HoursPerWeek,
        generation.Status,
        generation.RoadmapId,
        generation.Error,
        generation.CreatedAt,
        generation.StartedAt,
        generation.FinishedAt);
}
