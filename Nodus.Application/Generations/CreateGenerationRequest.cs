using Nodus.Domain.Enums;

namespace Nodus.Application.Generations;

/// <summary>
/// The body of POST /api/v1/generations. Nullable, so a missing field is a 400 with a clear message
/// instead of a silent default.
/// </summary>
public record CreateGenerationRequest(
    string? GoalPrompt,
    KnowledgeLevel? KnowledgeLevel,
    int? HoursPerWeek);
