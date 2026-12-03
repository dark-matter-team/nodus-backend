using System.Text.RegularExpressions;
using Nodus.Domain;
using Nodus.Domain.Entities;
using Nodus.Domain.Enums;

namespace Nodus.Application.Generations;

/// <summary>
/// Builds the AI request for a goal and turns the AI's draft into database entities:
/// string ids -> Guids, prerequisites -> a single parent (tree), statuses, and a starting X/Y layout.
/// </summary>
public static partial class AiRoadmapMapper
{
    public const double LevelSpacingX = 280;
    public const double SiblingSpacingY = 160;

    private const int MaxTags = 5;
    private const int MaxTagLength = 30;

    [GeneratedRegex(@"\p{IsCyrillic}")]
    private static partial Regex Cyrillic();

    public static AiGenerationRequest ToRequest(string goal, KnowledgeLevel knowledgeLevel, int hoursPerWeek) => new(
        goal,
        knowledgeLevel,
        hoursPerWeek,
        // The roadmap is written in the language of the goal itself.
        Language: Cyrillic().IsMatch(goal) ? "uk" : "en",
        FreeResourcesOnly: true);

    public static Roadmap ToEntity(
        AiRoadmapDraft source, Guid userId, string goal, KnowledgeLevel knowledgeLevel, int hoursPerWeek)
    {
        var parentOf = CollapseToTree(source.Nodes);
        var ids = source.Nodes.ToDictionary(n => n.Id, _ => Guid.NewGuid());
        var nodes = new Dictionary<string, RoadmapNode>();

        // Parents are always created before their children, so statuses can follow the parent.
        foreach (var draftNode in TopologicalOrder(source.Nodes, parentOf))
        {
            var parentId = parentOf[draftNode.Id];
            var parent = parentId is null ? null : nodes[parentId];
            var parentDone = parent is null || parent.Status == NodeStatus.Completed;

            // "known" topics count as done only if the path to them is done too; otherwise the tree
            // would contain completed nodes behind locked ones.
            var completed = draftNode.Status == AiNodeStatus.Known && parentDone;
            var status = completed ? NodeStatus.Completed : parentDone ? NodeStatus.Available : NodeStatus.Locked;

            nodes[draftNode.Id] = new RoadmapNode
            {
                Id = ids[draftNode.Id],
                ParentNodeId = parent?.Id,
                Title = Truncate(draftNode.Title.Trim(), FieldLimits.Title),
                Description = string.Join(" ", new[] { draftNode.Description, draftNode.Why }
                    .Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim())),
                Category = draftNode.Category switch
                {
                    AiNodeCategory.Practice => NodeCategory.Practice,
                    AiNodeCategory.Project => NodeCategory.Project,
                    _ => NodeCategory.Theory,
                },
                EstimatedMinutes = draftNode.EstimatedHours > 0 ? draftNode.EstimatedHours * 60 : 30,
                Status = status,
                CompletedAt = completed ? DateTime.UtcNow : null,
                ChecklistItems = draftNode.Steps
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Select((s, i) => new NodeChecklistItem
                    {
                        Title = Truncate(s.Trim(), FieldLimits.Title),
                        IsCompleted = completed,
                        SortOrder = i + 1,
                    })
                    .ToList(),
                Resources = draftNode.Resources
                    .Select(r => new NodeResource { Title = r.Title, Url = r.Url, Type = r.Type, IsFree = r.Free })
                    .ToList(),
            };
        }

        var orderedNodes = source.Nodes.Select(n => nodes[n.Id]).ToList();
        ApplyTreeLayout(orderedNodes);

        return new Roadmap
        {
            OwnerId = userId,
            Title = Truncate(goal, FieldLimits.Title),
            GoalPrompt = goal,
            Description = string.IsNullOrWhiteSpace(source.Summary) ? null : source.Summary.Trim(),
            KnowledgeLevel = knowledgeLevel,
            HoursPerWeek = hoursPerWeek,
            Status = orderedNodes.All(n => n.Status == NodeStatus.Completed) ? RoadmapStatus.Completed : RoadmapStatus.Active,
            Tags = NormalizeTags(source.Tags),
            Nodes = orderedNodes,
        };
    }

    /// <summary>
    /// The app stores a tree (one parent per node). If the model still returns several prerequisites,
    /// the deepest one is kept as the parent: it is the last thing to learn before this node.
    /// </summary>
    public static Dictionary<string, string?> CollapseToTree(IReadOnlyList<AiDraftNode> nodes)
    {
        var byId = nodes.ToDictionary(n => n.Id);
        var depth = new Dictionary<string, int>();

        int DepthOf(string id, HashSet<string> visiting)
        {
            if (depth.TryGetValue(id, out var known)) return known;
            if (!visiting.Add(id)) return 0; // defensive: the validator already rejects cycles

            var prerequisites = byId[id].Prerequisites.Where(p => p != id && byId.ContainsKey(p)).ToList();
            var result = prerequisites.Count == 0 ? 0 : 1 + prerequisites.Max(p => DepthOf(p, visiting));

            visiting.Remove(id);
            depth[id] = result;
            return result;
        }

        return nodes.ToDictionary(
            n => n.Id,
            n => n.Prerequisites
                .Where(p => p != n.Id && byId.ContainsKey(p))
                .OrderByDescending(p => DepthOf(p, []))
                .FirstOrDefault());
    }

    /// <summary>
    /// Left-to-right tidy tree: X by depth, leaves get consecutive rows, a parent sits in the middle of its children.
    /// </summary>
    public static void ApplyTreeLayout(IReadOnlyList<RoadmapNode> nodes)
    {
        var children = nodes
            .Where(n => n.ParentNodeId.HasValue)
            .GroupBy(n => n.ParentNodeId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        var nextRow = 0;

        double Place(RoadmapNode node, int depth)
        {
            node.PositionX = depth * LevelSpacingX;

            if (!children.TryGetValue(node.Id, out var kids))
            {
                node.PositionY = nextRow++ * SiblingSpacingY;
                return node.PositionY;
            }

            var ys = kids.Select(k => Place(k, depth + 1)).ToList();
            node.PositionY = (ys.First() + ys.Last()) / 2;
            return node.PositionY;
        }

        foreach (var root in nodes.Where(n => n.ParentNodeId is null))
            Place(root, 0);
    }

    private static IEnumerable<AiDraftNode> TopologicalOrder(
        IReadOnlyList<AiDraftNode> nodes, Dictionary<string, string?> parentOf)
    {
        var emitted = new HashSet<string>();
        var byId = nodes.ToDictionary(n => n.Id);

        IEnumerable<AiDraftNode> Visit(AiDraftNode node)
        {
            if (emitted.Contains(node.Id)) yield break;

            if (parentOf[node.Id] is { } parentId && !emitted.Contains(parentId))
                foreach (var ancestor in Visit(byId[parentId]))
                    yield return ancestor;

            if (emitted.Add(node.Id))
                yield return node;
        }

        return nodes.SelectMany(Visit).ToList();
    }

    private static List<string> NormalizeTags(IEnumerable<string> tags) => tags
        .Select(t => t.Trim().ToLowerInvariant())
        .Where(t => t.Length is > 0 and <= MaxTagLength)
        .Distinct()
        .Take(MaxTags)
        .ToList();

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
