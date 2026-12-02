using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Nodus.Application.Interfaces;
using Nodus.Domain;
using Nodus.Domain.Entities;

namespace Nodus.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IAppDbContext
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Roadmap> Roadmaps => Set<Roadmap>();
    public DbSet<RoadmapNode> RoadmapNodes => Set<RoadmapNode>();
    public DbSet<NodeChecklistItem> NodeChecklistItems => Set<NodeChecklistItem>();
    public DbSet<Generation> Generations => Set<Generation>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<User>(user =>
        {
            user.Property(u => u.Email).HasMaxLength(FieldLimits.Email);
            user.Property(u => u.Nickname).HasMaxLength(FieldLimits.Nickname);
            user.Property(u => u.GoogleId).HasMaxLength(FieldLimits.GoogleId);

            user.HasIndex(u => u.Email).IsUnique();

            // Nickname uniqueness is case-insensitive: the unique expression index
            // "IX_Users_Nickname_Lower" ON lower("Nickname") is created by raw SQL in a migration,
            // because EF Core cannot describe expression indexes in the model.
        });


        modelBuilder.Entity<Roadmap>(roadmap =>
        {
            roadmap.Property(r => r.Title).HasMaxLength(FieldLimits.Title);
            roadmap.Property(r => r.GoalPrompt).HasMaxLength(FieldLimits.GoalPrompt);
            roadmap.Property(r => r.KnowledgeLevel).HasConversion<string>().HasMaxLength(FieldLimits.EnumValue);
            roadmap.Property(r => r.Status).HasConversion<string>().HasMaxLength(FieldLimits.EnumValue);

            // Public catalog: only public rows, already sorted the way GetPublicRoadmapsAsync sorts.
            roadmap.HasIndex(r => new { r.ClonesCount, r.CreatedAt })
                .IsDescending(true, true)
                .HasFilter("\"IsPublic\" = true")
                .HasDatabaseName("IX_Roadmaps_Public_ClonesCount_CreatedAt");

            // "My roadmaps": WHERE OwnerId = @id ORDER BY CreatedAt DESC without a separate sort step.
            roadmap.HasIndex(r => new { r.OwnerId, r.CreatedAt })
                .IsDescending(false, true);

            roadmap.HasOne<Roadmap>()
                .WithMany()
                .HasForeignKey(r => r.ClonedFromId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<RoadmapNode>(node =>
        {
            node.Property(n => n.Title).HasMaxLength(FieldLimits.Title);
            node.Property(n => n.Category).HasConversion<string>().HasMaxLength(FieldLimits.EnumValue);
            node.Property(n => n.Status).HasConversion<string>().HasMaxLength(FieldLimits.EnumValue);

            // AI-suggested learning links: always read with the node, never queried on their own -> one jsonb column.
            node.OwnsMany(n => n.Resources, resource => resource.ToJson());

            // Restrict is intentional: deleting a roadmap/user cascades over all its nodes in one statement
            // (verified on PostgreSQL 16), and NodeService re-links children before deleting a single node.
            node.HasOne(n => n.ParentNode)
                .WithMany()
                .HasForeignKey(n => n.ParentNodeId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<NodeChecklistItem>()
            .Property(i => i.Title).HasMaxLength(FieldLimits.Title);

        modelBuilder.Entity<Generation>(generation =>
        {
            generation.Property(g => g.GoalPrompt).HasMaxLength(FieldLimits.GoalPrompt);
            generation.Property(g => g.KnowledgeLevel).HasConversion<string>().HasMaxLength(FieldLimits.EnumValue);
            generation.Property(g => g.Status).HasConversion<string>().HasMaxLength(FieldLimits.EnumValue);
            generation.Property(g => g.Error).HasMaxLength(FieldLimits.GenerationError);
            generation.Property(g => g.Model).HasMaxLength(FieldLimits.ModelName);

            generation.HasOne<User>()
                .WithMany()
                .HasForeignKey(g => g.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            // The history stays when the generated roadmap is deleted.
            generation.HasOne<Roadmap>()
                .WithMany()
                .HasForeignKey(g => g.RoadmapId)
                .OnDelete(DeleteBehavior.SetNull);

            // At most one active generation per user: a second POST gets 409, and a double tap cannot slip through.
            generation.HasIndex(g => g.UserId)
                .IsUnique()
                .HasFilter("\"Status\" IN ('Queued', 'Generating')")
                .HasDatabaseName("IX_Generations_UserId_Active");

            // A user's generations by time: rate limits (KNU-101) and the user FK.
            generation.HasIndex(g => new { g.UserId, g.CreatedAt });
        });
    }
    public Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default) =>
        Database.BeginTransactionAsync(cancellationToken);
}
