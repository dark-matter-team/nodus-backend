using Nodus.Domain.Enums;

namespace Nodus.Api.DTOs;

public record UpdateStatusRequest(RoadmapStatus Status);

public record RoadmapSummaryDto(
    Guid Id,
    string Title,
    RoadmapStatus Status,
    KnowledgeLevel KnowledgeLevel,
    int HoursPerWeek,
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
    List<NodeDto> Nodes,
    string? Description
);