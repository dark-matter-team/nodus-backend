using Nodus.Application.Generations;

namespace Nodus.Api.Tests;

/// <summary>"What the backend relies on" (ai-service-contract.md), checked before the mapper.</summary>
public class AiDraftValidatorTests
{
    [Fact]
    public void ValidDraft_Passes()
    {
        Assert.Null(AiDraftValidator.Validate(Draft(Node("a"), Node("b", "a"), Node("c", "a", "b"))));
    }

    [Fact]
    public void OverLongTexts_AreNotRejected_TheMapperCutsThem()
    {
        var longTitle = Node("a") with { Title = new string('x', 1000), Steps = [new string('y', 1000)] };

        Assert.Null(AiDraftValidator.Validate(Draft(longTitle, Node("b", "a"), Node("c", "b"))));
    }

    public static TheoryData<string, AiRoadmapDraft> BrokenDrafts => new()
    {
        { "Expected 3-50 nodes", Draft(Node("a"), Node("b", "a")) },
        { "Expected 3-50 nodes", Draft(Enumerable.Range(0, 51).Select(i => Node($"n{i}")).ToArray()) },
        { "empty id", Draft(Node(" "), Node("b"), Node("c")) },
        { "Duplicate node id 'a'", Draft(Node("a"), Node("a"), Node("c")) },
        { "empty title", Draft(Node("a") with { Title = "  " }, Node("b"), Node("c")) },
        { "estimated_hours", Draft(Node("a") with { EstimatedHours = -1 }, Node("b"), Node("c")) },
        { "estimated_hours", Draft(Node("a") with { EstimatedHours = 501 }, Node("b"), Node("c")) },
        { "lists itself", Draft(Node("a", "a"), Node("b"), Node("c")) },
        { "unknown prerequisite 'x'", Draft(Node("a"), Node("b", "x"), Node("c")) },
        { "cycle", Draft(Node("a", "c"), Node("b", "a"), Node("c", "b")) },
        { "not http(s)", Draft(Node("a") with { Resources = [new("Doc", "javascript:alert(1)", "docs", true)] }, Node("b"), Node("c")) },
        { "not http(s)", Draft(Node("a") with { Resources = [new("Doc", "ftp://example.com/a", "docs", true)] }, Node("b"), Node("c")) },
        { "not http(s)", Draft(Node("a") with { Resources = [new("Doc", "/relative", "docs", true)] }, Node("b"), Node("c")) },
    };

    [Theory]
    [MemberData(nameof(BrokenDrafts))]
    public void BrokenDraft_IsRejected(string expectedProblem, AiRoadmapDraft draft)
    {
        Assert.Contains(expectedProblem, AiDraftValidator.Validate(draft));
    }

    private static AiRoadmapDraft Draft(params AiDraftNode[] nodes) => new("Summary", ["tag"], nodes);

    private static AiDraftNode Node(string id, params string[] prerequisites) => new()
    {
        Id = id,
        Title = $"Title {id}",
        Description = "Description",
        Prerequisites = prerequisites,
        EstimatedHours = 4,
        Steps = ["Step"],
        Resources = [new AiDraftResource("Docs", "https://example.com/docs", "docs", true)],
    };
}
