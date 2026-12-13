using Nodus.Domain.Enums;

namespace Nodus.Application.Roadmaps;

public record GenerateRoadmapRequest(
    string GoalPrompt,
    KnowledgeLevel KnowledgeLevel,
    string TimeCommitment
);

public record UpdateStatusRequest(RoadmapStatus Status);

public record RoadmapSummaryDto(
    Guid Id,
    string Title,
    RoadmapStatus Status,
    KnowledgeLevel KnowledgeLevel,
    int HoursPerWeek,
    // Kept until the app moves to POST /api/v1/generations (KNU-40), so the current app keeps working; use HoursPerWeek.
    string TimeCommitment,
    int TotalNodesCount,
    int CompletedNodesCount,
    bool IsPublic
);

public record RoadmapFullDto(
    Guid Id,
    string Title,
    RoadmapStatus Status,
    bool IsPublic,
    List<string> Tags,
    List<RoadmapNodeDto> Nodes,
    string? Description
);

public record RoadmapNodeDto(
    Guid Id,
    Guid? ParentNodeId,
    string Title,
    string Description,
    NodeCategory Category,
    int EstimatedMinutes,
    NodeStatus Status,
    double PositionX,
    double PositionY,
    List<RoadmapChecklistItemDto> Checklist,
    List<RoadmapNodeResourceDto> Resources
);

public record RoadmapChecklistItemDto(
    Guid Id,
    string Title,
    bool IsCompleted,
    int SortOrder
);

public record RoadmapNodeResourceDto(
    string Title,
    string Url,
    string Type,
    bool IsFree
);