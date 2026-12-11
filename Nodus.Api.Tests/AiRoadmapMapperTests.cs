using Nodus.Application.Roadmaps;
using Nodus.Application.Generations;
using Nodus.Domain.Entities;
using Nodus.Domain.Enums;

namespace Nodus.Api.Tests;

public class AiRoadmapMapperTests
{
    private static AiDraftNode Node(string id, string[]? pre = null, AiNodeStatus status = AiNodeStatus.Todo) => new()
    {
        Id = id,
        Title = id,
        Description = "d",
        Why = "w",
        Status = status,
        Prerequisites = pre ?? [],
        EstimatedHours = 2,
        Steps = ["step 1", "step 2"],
    };

    private static AiRoadmapDraft Draft(params AiDraftNode[] nodes) =>
        new("Summary", ["Python", " python ", "Data"], nodes);

    private static Roadmap ToEntity(AiRoadmapDraft draft) =>
        AiRoadmapMapper.ToEntity(draft, Guid.NewGuid(), "Learn Python", KnowledgeLevel.Beginner, 5);

    [Theory]
    [InlineData("5 hrs/week", 5)]
    [InlineData("10", 10)]
    [InlineData("", 5)]
    [InlineData("a lot", 5)]
    [InlineData("0 hrs/week", 5)]
    [InlineData("40", 40)]
    [InlineData("200 hrs/week", 40)]
    public void Parses_hours_per_week(string input, int expected) =>
        Assert.Equal(expected, TimeCommitment.ParseHoursPerWeek(input));

    [Theory]
    [InlineData("Learn Python", "en")]
    [InlineData("Вивчити Python", "uk")]
    public void Picks_language_of_the_goal(string goal, string expected) =>
        Assert.Equal(expected, AiRoadmapMapper.ToRequest(goal, KnowledgeLevel.Beginner, 5).Language);

    [Fact]
    public void Several_prerequisites_collapse_to_the_deepest_one()
    {
        // a -> b -> c, and d requires both a and c: c is deeper, so it becomes the parent.
        var parents = AiRoadmapMapper.CollapseToTree(
            [Node("a"), Node("b", ["a"]), Node("c", ["b"]), Node("d", ["a", "c"])]);

        Assert.Null(parents["a"]);
        Assert.Equal("c", parents["d"]);
    }

    [Fact]
    public void Maps_ids_statuses_checklist_and_tags()
    {
        var roadmap = ToEntity(Draft(Node("a"), Node("b", ["a"])));

        var root = roadmap.Nodes[0];
        var child = roadmap.Nodes[1];

        Assert.Equal(root.Id, child.ParentNodeId);
        Assert.NotEqual(Guid.Empty, root.Id);
        Assert.Equal(NodeStatus.Available, root.Status);
        Assert.Equal(NodeStatus.Locked, child.Status);
        Assert.Equal(["step 1", "step 2"], root.ChecklistItems.Select(c => c.Title));
        Assert.Equal(120, root.EstimatedMinutes);
        Assert.Equal("d w", root.Description);
        Assert.Equal(["python", "data"], roadmap.Tags);
        Assert.Equal(5, roadmap.HoursPerWeek);
        Assert.Equal(RoadmapStatus.Active, roadmap.Status);
    }

    [Fact]
    public void Known_topics_are_completed_only_when_their_parent_is_done()
    {
        var roadmap = ToEntity(Draft(
            Node("a", status: AiNodeStatus.Known),
            Node("b", ["a"]),
            Node("c", ["b"], AiNodeStatus.Known)));

        Assert.Equal(NodeStatus.Completed, roadmap.Nodes[0].Status);
        Assert.All(roadmap.Nodes[0].ChecklistItems, i => Assert.True(i.IsCompleted));
        Assert.Equal(NodeStatus.Available, roadmap.Nodes[1].Status); // unlocked by the known parent
        Assert.Equal(NodeStatus.Locked, roadmap.Nodes[2].Status);    // known, but behind an unfinished node
    }

    [Fact]
    public void Child_listed_before_parent_still_gets_the_parent_status()
    {
        var roadmap = ToEntity(Draft(Node("b", ["a"]), Node("a", status: AiNodeStatus.Known)));

        Assert.Equal(NodeStatus.Available, roadmap.Nodes[0].Status);
    }

    [Fact]
    public void Layout_places_levels_left_to_right_and_parent_between_children()
    {
        var roadmap = ToEntity(Draft(
            Node("root"), Node("left", ["root"]), Node("right", ["root"]), Node("leaf", ["left"])));

        var byTitle = roadmap.Nodes.ToDictionary(n => n.Title);

        Assert.Equal(0, byTitle["root"].PositionX);
        Assert.Equal(AiRoadmapMapper.LevelSpacingX, byTitle["left"].PositionX);
        Assert.Equal(2 * AiRoadmapMapper.LevelSpacingX, byTitle["leaf"].PositionX);
        Assert.Equal(
            (byTitle["left"].PositionY + byTitle["right"].PositionY) / 2,
            byTitle["root"].PositionY);
        Assert.NotEqual(byTitle["left"].PositionY, byTitle["right"].PositionY);
    }
}
