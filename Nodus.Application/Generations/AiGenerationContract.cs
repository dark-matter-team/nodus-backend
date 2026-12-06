using Nodus.Domain.Enums;

namespace Nodus.Application.Generations;

// The request and the answer of an AI generation, shaped like POST /v1/generate in ai-service-contract.md.
// Both the generator embedded in the backend and the separate AI service (KNU-100) return these types,
// so the mapper and the generation code do not depend on which one is used.

public sealed record AiGenerationRequest(
    string Goal,
    KnowledgeLevel KnowledgeLevel,
    int HoursPerWeek,
    string Language,
    bool FreeResourcesOnly)
{
    /// <summary>
    /// The generation id, sent to the AI service as the X-Request-Id header (not in the body), so one generation
    /// can be followed in the logs of both services. Null for the old synchronous endpoint: the client makes one up.
    /// </summary>
    public Guid? RequestId { get; init; }
}

public sealed record AiGenerationResult(
    AiRoadmapDraft Draft,
    AiUsage Usage,
    string? Model,
    IReadOnlyList<string> Warnings);

/// <summary>
/// A graph draft: string ids and any number of prerequisites per node.
/// <see cref="AiRoadmapMapper"/> turns it into a tree of entities.
/// </summary>
public sealed record AiRoadmapDraft(
    string Summary,
    IReadOnlyList<string> Tags,
    IReadOnlyList<AiDraftNode> Nodes);

public sealed record AiDraftNode
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public string Why { get; init; } = "";
    public AiNodeStatus Status { get; init; } = AiNodeStatus.Todo;
    public IReadOnlyList<string> Prerequisites { get; init; } = [];
    public int EstimatedHours { get; init; }
    public AiNodeCategory Category { get; init; } = AiNodeCategory.Theory;
    public IReadOnlyList<string> Steps { get; init; } = [];
    public IReadOnlyList<AiDraftResource> Resources { get; init; } = [];
}

public sealed record AiDraftResource(string Title, string Url, string Type, bool Free);

/// <summary>Tokens and web searches used by one generation (saved per generation, KNU-101).</summary>
public sealed record AiUsage(long InputTokens, long OutputTokens, long WebSearches);

/// <summary>How well the user already knows a topic, as the AI assessed it.</summary>
public enum AiNodeStatus
{
    Todo,
    Refresh,
    Known,
}

public enum AiNodeCategory
{
    Theory,
    Practice,
    Project,
}
