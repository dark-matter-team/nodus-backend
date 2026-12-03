using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Nodus.Api.Data;
using Nodus.Domain.Entities;
using Nodus.Domain.Enums;

namespace Nodus.Api.Tests;

/// <summary>
/// A real database in memory (SQLite): filters, ExecuteUpdate, transactions and the unique index run as SQL.
/// It lives as long as its connection, so every context of one test sees the same data.
/// </summary>
public sealed class SqliteTestDatabase : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public SqliteTestDatabase()
    {
        _connection.Open();
        using var db = CreateContext();
        db.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    public AppDbContext CreateContext(params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .AddInterceptors(interceptors)
            .Options);

    public async Task<User> AddUserAsync(string nickname)
    {
        var user = new User { Email = $"{nickname}@test.com", Nickname = nickname };
        await using var db = CreateContext();
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    /// <summary>Adds a generation with the timestamps its status would have at <paramref name="now"/>.</summary>
    public async Task<Generation> AddGenerationAsync(
        User user, GenerationStatus status, DateTime now, DateTime? createdAt = null, DateTime? startedAt = null)
    {
        var generation = new Generation
        {
            UserId = user.Id,
            GoalPrompt = "Learn Go",
            KnowledgeLevel = KnowledgeLevel.Beginner,
            HoursPerWeek = 5,
            Status = status,
            CreatedAt = createdAt ?? now.AddMinutes(-1),
            StartedAt = status == GenerationStatus.Queued ? null : startedAt ?? now.AddSeconds(-30),
            FinishedAt = status is GenerationStatus.Completed or GenerationStatus.Failed or GenerationStatus.Cancelled
                ? now.AddSeconds(-5)
                : null
        };

        await using var db = CreateContext();
        db.Generations.Add(generation);
        await db.SaveChangesAsync();
        return generation;
    }

    public async Task<Generation> LoadGenerationAsync(Guid id)
    {
        await using var db = CreateContext();
        return await db.Generations.AsNoTracking().SingleAsync(g => g.Id == id);
    }
}
