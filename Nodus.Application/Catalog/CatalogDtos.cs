using Nodus.Domain.Enums;

namespace Nodus.Application.Catalog;

public record PublishRoadmapRequest(
    string Title,
    string PublicDescription,
    List<string> Tags,
    KnowledgeLevel KnowledgeLevel
);

public record PublicRoadmapSummaryDto(
    Guid Id,
    string Title,
    string? PublicDescription,
    string AuthorNickname,
    string? AuthorAvatarUrl,
    KnowledgeLevel KnowledgeLevel,
    int HoursPerWeek,
    List<string> Tags,
    int NodesCount,
    int ClonesCount
);

public record PublicRoadmapFullDto(
    Guid Id,
    string Title,
    string? PublicDescription,
    string AuthorNickname,
    string? AuthorAvatarUrl,
    KnowledgeLevel KnowledgeLevel,
    int HoursPerWeek,
    List<string> Tags,
    int ClonesCount,
    List<CatalogNodeDto> Nodes
);

public record CatalogNodeDto(
    Guid Id,
    Guid? ParentNodeId,
    string Title,
    string Description,
    NodeCategory Category,
    int EstimatedMinutes,
    NodeStatus Status,
    double PositionX,
    double PositionY,
    List<CatalogChecklistItemDto> Checklist,
    List<CatalogNodeResourceDto> Resources
);

public record CatalogChecklistItemDto(
    Guid Id,
    string Title,
    bool IsCompleted,
    int SortOrder
);

public record CatalogNodeResourceDto(
    string Title,
    string Url,
    string Type,
    bool IsFree
);

public record CloneRoadmapResponse(
    Guid NewRoadmapId
);