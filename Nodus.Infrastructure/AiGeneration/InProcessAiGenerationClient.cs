using Microsoft.Extensions.Logging;
using Nodus.Agent.Pipeline;
using Nodus.Application.Generation;
using AgentModels = Nodus.Agent.Models;

namespace Nodus.Infrastructure.AiGeneration;

/// <summary>
/// Runs the AI generation inside the backend process (the Nodus.Agent copy) and returns it in the
/// AI service's contract shape. Removed together with Nodus.Agent once the backend calls the AI service (KNU-100).
/// </summary>
public sealed class InProcessAiGenerationClient(
    RoadmapGenerator generator,
    ILogger<InProcessAiGenerationClient> logger) : IAiGenerationClient
{
    public async Task<AiGenerationResult> GenerateAsync(AiGenerationRequest request, CancellationToken cancellationToken)
    {
        GenerationResult result;
        try
        {
            result = await generator.GenerateAsync(ToProfile(request), ct: cancellationToken);
        }
        catch (RoadmapGenerationException ex)
        {
            // The generator's own message is safe to show (e.g. the model could not build a valid graph).
            logger.LogWarning(ex, "AI generation failed for goal '{Goal}'", request.Goal);
            throw new AiGenerationException($"Could not generate the roadmap: {ex.Message}", ex);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            // Provider errors and timeouts: details go to the log only.
            logger.LogError(ex, "AI provider error for goal '{Goal}'", request.Goal);
            throw new AiGenerationException("The AI service is temporarily unavailable. Please try again in a minute.", ex);
        }

        return ToResult(result);
    }

    private static AgentModels.UserProfile ToProfile(AiGenerationRequest request) => new()
    {
        Goal = request.Goal,
        Background = $"Self-assessed overall level for this goal: {request.KnowledgeLevel}.",
        HoursPerWeek = request.HoursPerWeek,
        Language = request.Language,
        FreeResourcesOnly = request.FreeResourcesOnly,
    };

    private static AiGenerationResult ToResult(GenerationResult result) => new(
        new AiRoadmapDraft(
            result.Roadmap.Summary,
            result.Roadmap.Tags,
            result.Roadmap.Nodes.Select(ToDraftNode).ToList()),
        // Cache reads are input tokens too, as in the AI service's response.
        new AiUsage(
            result.Usage.InputTokens + result.Usage.CacheReadTokens,
            result.Usage.OutputTokens,
            result.Usage.WebSearches),
        result.Model,
        result.Warnings);

    private static AiDraftNode ToDraftNode(AgentModels.RoadmapNode node) => new()
    {
        Id = node.Id,
        Title = node.Title,
        Description = node.Description,
        Why = node.Why,
        Status = node.Status switch
        {
            AgentModels.NodeStatus.Known => AiNodeStatus.Known,
            AgentModels.NodeStatus.Refresh => AiNodeStatus.Refresh,
            _ => AiNodeStatus.Todo,
        },
        Prerequisites = node.Prerequisites,
        EstimatedHours = node.EstimatedHours,
        Category = node.Category switch
        {
            AgentModels.NodeCategory.Practice => AiNodeCategory.Practice,
            AgentModels.NodeCategory.Project => AiNodeCategory.Project,
            _ => AiNodeCategory.Theory,
        },
        Steps = node.Steps,
        Resources = node.Resources.Select(r => new AiDraftResource(r.Title, r.Url, r.Type, r.Free)).ToList(),
    };
}
