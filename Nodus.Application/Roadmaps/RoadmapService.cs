using Microsoft.EntityFrameworkCore;
using Nodus.Application.Exceptions;
using Nodus.Application.Interfaces;
using Nodus.Domain.Entities;
using Nodus.Domain.Enums;

namespace Nodus.Application.Roadmaps;

public class RoadmapService(IAppDbContext dbContext)
{
    public async Task<List<RoadmapSummaryDto>> GetUserRoadmapsAsync(Guid userId)
    {
        return await dbContext.Roadmaps
            .AsNoTracking()
            .Where(r => r.OwnerId == userId)
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => new RoadmapSummaryDto(
                r.Id,
                r.Title,
                r.Status,
                r.KnowledgeLevel,
                r.HoursPerWeek,
                r.Nodes.Count,
                r.Nodes.Count(n => n.Status == NodeStatus.Completed),
                r.IsPublic
            ))
            .ToListAsync();
    }

    public async Task<RoadmapFullDto> GetFullTreeAsync(Guid roadmapId, Guid userId)
    {
        var roadmap = await dbContext.Roadmaps
            .AsNoTracking()
            .Include(r => r.Nodes)
                .ThenInclude(n => n.ChecklistItems)
            .FirstOrDefaultAsync(r => r.Id == roadmapId && r.OwnerId == userId)
            ?? throw new NotFoundException("Roadmap not found");

        return MapFullDto(roadmap);
    }

    public async Task UpdateStatusAsync(Guid roadmapId, Guid userId, RoadmapStatus status)
    {
        // "Completed" is set only by completing the last node, never manually.
        if (status is not (RoadmapStatus.Active or RoadmapStatus.Archived))
            throw new ValidationException("Status can only be changed to Active or Archived");

        var updatedRows = await dbContext.Roadmaps
            .Where(r => r.Id == roadmapId && r.OwnerId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, status));

        if (updatedRows == 0)
            throw new NotFoundException("Roadmap not found");
    }

    public async Task DeleteRoadmapAsync(Guid roadmapId, Guid userId)
    {
        // Nodes and checklist items are removed by the database cascade.
        var deletedRows = await dbContext.Roadmaps
            .Where(r => r.Id == roadmapId && r.OwnerId == userId)
            .ExecuteDeleteAsync();

        if (deletedRows == 0)
            throw new NotFoundException("Roadmap not found");
    }

    private static RoadmapFullDto MapFullDto(Roadmap roadmap) => new(
        roadmap.Id,
        roadmap.Title,
        roadmap.Status,
        roadmap.IsPublic,
        roadmap.Tags,
        roadmap.Nodes.Select(MapNodeDto).ToList(),
        roadmap.Description);

    private static RoadmapNodeDto MapNodeDto(RoadmapNode node) => new(
        node.Id,
        node.ParentNodeId,
        node.Title,
        node.Description,
        node.Category,
        node.EstimatedMinutes,
        node.Status,
        node.PositionX,
        node.PositionY,
        node.ChecklistItems
            .OrderBy(c => c.SortOrder)
            .Select(c => new RoadmapChecklistItemDto(c.Id, c.Title, c.IsCompleted, c.SortOrder))
            .ToList(),
        (node.Resources ?? [])
            .Select(r => new RoadmapNodeResourceDto(r.Title, r.Url, r.Type, r.IsFree))
            .ToList());
}