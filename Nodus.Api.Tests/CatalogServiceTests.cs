using Microsoft.EntityFrameworkCore;
using Nodus.Api.DTOs;
using Nodus.Api.Services;
using Nodus.Domain.Entities;
using Nodus.Domain.Enums;

namespace Nodus.Api.Tests;

/// <summary>The public catalog shows the tree's hours per week next to its level (KNU-110).</summary>
public sealed class CatalogServiceTests : IAsyncLifetime
{
    private readonly SqliteTestDatabase _database = new();
    private User _author = null!;
    private User _reader = null!;

    public async Task InitializeAsync()
    {
        _author = await _database.AddUserAsync("author");
        _reader = await _database.AddUserAsync("reader");
    }

    public Task DisposeAsync()
    {
        _database.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task PublishRoadmapAsync_ReturnsHoursPerWeek()
    {
        var roadmap = await AddRoadmapAsync(hoursPerWeek: 7, isPublic: false);

        await using var db = _database.CreateContext();
        var dto = await new CatalogService(db).PublishRoadmapAsync(
            roadmap.Id, _author.Id, new PublishRoadmapRequest("Learn Go", "", [], KnowledgeLevel.Beginner));

        Assert.Equal(7, dto.HoursPerWeek);
    }

    [Fact]
    public async Task GetPublicRoadmapsAsync_ReturnsHoursPerWeekOfEachTree()
    {
        var fiveHours = await AddRoadmapAsync(hoursPerWeek: 5, isPublic: true);
        var twentyHours = await AddRoadmapAsync(hoursPerWeek: 20, isPublic: true);

        await using var db = _database.CreateContext();
        var list = await new CatalogService(db).GetPublicRoadmapsAsync(search: null, tag: null, level: null);

        Assert.Equal(2, list.Count);
        Assert.Equal(5, list.Single(r => r.Id == fiveHours.Id).HoursPerWeek);
        Assert.Equal(20, list.Single(r => r.Id == twentyHours.Id).HoursPerWeek);
    }

    [Fact]
    public async Task GetPublicRoadmapByIdAsync_ReturnsHoursPerWeek()
    {
        var roadmap = await AddRoadmapAsync(hoursPerWeek: 10, isPublic: true);

        await using var db = _database.CreateContext();
        var dto = await new CatalogService(db).GetPublicRoadmapByIdAsync(roadmap.Id);

        Assert.Equal(10, dto.HoursPerWeek);
    }

    [Fact]
    public async Task ClonePublicRoadmapAsync_CopiesHoursPerWeek()
    {
        var roadmap = await AddRoadmapAsync(hoursPerWeek: 3, isPublic: true);

        Guid cloneId;
        await using (var db = _database.CreateContext())
        {
            cloneId = (await new CatalogService(db).ClonePublicRoadmapAsync(roadmap.Id, _reader.Id)).NewRoadmapId;
        }

        await using var check = _database.CreateContext();
        var clone = await check.Roadmaps.AsNoTracking().SingleAsync(r => r.Id == cloneId);
        Assert.Equal(_reader.Id, clone.OwnerId);
        Assert.Equal(3, clone.HoursPerWeek);
    }

    private async Task<Roadmap> AddRoadmapAsync(int hoursPerWeek, bool isPublic)
    {
        var roadmap = new Roadmap
        {
            OwnerId = _author.Id,
            Title = "Learn Go",
            GoalPrompt = "Learn Go",
            KnowledgeLevel = KnowledgeLevel.Beginner,
            HoursPerWeek = hoursPerWeek,
            IsPublic = isPublic,
            Nodes = [new RoadmapNode { Title = "Basics", Description = "Syntax", Status = NodeStatus.Available }]
        };

        await using var db = _database.CreateContext();
        db.Roadmaps.Add(roadmap);
        await db.SaveChangesAsync();
        return roadmap;
    }
}
