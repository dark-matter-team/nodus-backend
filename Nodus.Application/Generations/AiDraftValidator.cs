namespace Nodus.Application.Generations;

/// <summary>
/// Checks a draft from the AI service against "What the backend relies on" in ai-service-contract.md
/// before the mapper turns it into a tree. The service checks the same rules, but its answer comes over
/// the network, so a broken one must fail the generation instead of breaking the mapper.
/// Over-long texts are not rejected here: the mapper cuts them to the database limits.
/// </summary>
public static class AiDraftValidator
{
    public const int MinNodes = 3;
    public const int MaxNodes = 50;
    public const int MaxEstimatedHours = 500;

    /// <summary>Returns null when the draft is usable, otherwise the first problem (for the log, not for the user).</summary>
    public static string? Validate(AiRoadmapDraft draft)
    {
        if (draft.Nodes.Count is < MinNodes or > MaxNodes)
            return $"Expected {MinNodes}-{MaxNodes} nodes, got {draft.Nodes.Count}.";

        // JSON nulls inside lists are not caught by the deserializer's nullable checks.
        if (draft.Tags.Any(t => t is null))
            return "A tag is null.";

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in draft.Nodes)
        {
            if (node is null)
                return "A node is null.";
            if (node.Steps.Any(s => s is null) || node.Prerequisites.Any(p => p is null) || node.Resources.Any(r => r is null))
                return $"Node '{node.Id}' has a null step, prerequisite or resource.";
            if (string.IsNullOrWhiteSpace(node.Id))
                return "A node has an empty id.";
            if (!ids.Add(node.Id))
                return $"Duplicate node id '{node.Id}'.";
            if (string.IsNullOrWhiteSpace(node.Title))
                return $"Node '{node.Id}' has an empty title.";
            if (node.EstimatedHours is < 0 or > MaxEstimatedHours)
                return $"Node '{node.Id}': estimated_hours must be 0-{MaxEstimatedHours}.";

            foreach (var resource in node.Resources)
            {
                if (!Uri.TryCreate(resource.Url, UriKind.Absolute, out var url)
                    || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
                    return $"Node '{node.Id}': resource link '{resource.Url}' is not http(s).";
            }
        }

        foreach (var node in draft.Nodes)
        {
            foreach (var prerequisite in node.Prerequisites)
            {
                if (prerequisite == node.Id)
                    return $"Node '{node.Id}' lists itself as a prerequisite.";
                if (!ids.Contains(prerequisite))
                    return $"Node '{node.Id}' has an unknown prerequisite '{prerequisite}'.";
            }
        }

        return FindCycle(draft.Nodes) is { } cycleNode
            ? $"The prerequisites form a cycle through '{cycleNode}'."
            : null;
    }

    /// <summary>Depth-first search; returns a node on a cycle, or null. Ids are known to be unique and existing.</summary>
    private static string? FindCycle(IReadOnlyList<AiDraftNode> nodes)
    {
        var byId = nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);
        var done = new HashSet<string>(StringComparer.Ordinal);
        var onPath = new HashSet<string>(StringComparer.Ordinal);

        string? Visit(string id)
        {
            if (done.Contains(id)) return null;
            if (!onPath.Add(id)) return id;

            foreach (var prerequisite in byId[id].Prerequisites)
            {
                if (Visit(prerequisite) is { } found)
                    return found;
            }

            onPath.Remove(id);
            done.Add(id);
            return null;
        }

        return nodes.Select(n => Visit(n.Id)).FirstOrDefault(found => found is not null);
    }
}
