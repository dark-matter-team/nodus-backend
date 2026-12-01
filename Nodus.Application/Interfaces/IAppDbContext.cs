using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Nodus.Domain.Entities;

namespace Nodus.Application.Interfaces;

public interface IAppDbContext
{
    DbSet<User> Users { get; }
    DbSet<Roadmap> Roadmaps { get; }
    DbSet<RoadmapNode> RoadmapNodes { get; }
    DbSet<NodeChecklistItem> NodeChecklistItems { get; }
    DbSet<Nodus.Domain.Entities.Generation> Generations { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
    Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default);
}