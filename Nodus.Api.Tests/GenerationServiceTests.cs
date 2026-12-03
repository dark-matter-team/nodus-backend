using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Time.Testing;
using Nodus.Api.Data;
using Nodus.Application.Exceptions;
using Nodus.Application.Generations;
using Nodus.Domain.Entities;
using Nodus.Domain.Enums;

namespace Nodus.Api.Tests;

// SQLite in memory: a real database, so the filters, ExecuteUpdate and the unique index run as SQL.
public sealed class GenerationServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly FakeTimeProvider _time = new(Now);
    private readonly User _user = new() { Email = "user@test.com", Nickname = "user" };
    private readonly User _otherUser = new() { Email = "other@test.com", Nickname = "other" };

    public GenerationServiceTests()
    {
        _connection.Open();
        using var db = CreateDbContext();
        db.Database.EnsureCreated();
        db.Users.AddRange(_user, _otherUser);
        db.SaveChanges();
    }

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task GetAsync_OwnGeneration_ReturnsAllContractFields()
    {
        var generation = await AddGenerationAsync(_user, GenerationStatus.Generating);

        var dto = await CreateService().GetAsync(generation.Id, _user.Id);

        Assert.Equal(generation.Id, dto.GenerationId);
        Assert.Equal("Learn Go", dto.GoalPrompt);
        Assert.Equal(KnowledgeLevel.Beginner, dto.KnowledgeLevel);
        Assert.Equal(5, dto.HoursPerWeek);
        Assert.Equal(GenerationStatus.Generating, dto.Status);
        Assert.Null(dto.RoadmapId);
        Assert.Null(dto.Error);
        Assert.Equal(generation.CreatedAt, dto.CreatedAt);
        Assert.Equal(generation.StartedAt, dto.StartedAt);
        Assert.Null(dto.FinishedAt);
    }

    [Fact]
    public async Task GetAsync_AnotherUsersGeneration_ThrowsNotFound()
    {
        var generation = await AddGenerationAsync(_otherUser, GenerationStatus.Queued);

        await Assert.ThrowsAsync<NotFoundException>(() => CreateService().GetAsync(generation.Id, _user.Id));
    }

    [Fact]
    public async Task GetAsync_MissingGeneration_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => CreateService().GetAsync(Guid.NewGuid(), _user.Id));
    }

    [Fact]
    public async Task GetActiveAsync_ReturnsOnlyTheUsersQueuedOrGenerating()
    {
        await AddGenerationAsync(_user, GenerationStatus.Completed);
        await AddGenerationAsync(_user, GenerationStatus.Failed);
        var active = await AddGenerationAsync(_user, GenerationStatus.Queued);
        await AddGenerationAsync(_otherUser, GenerationStatus.Generating);

        var list = await CreateService().GetActiveAsync(_user.Id);

        Assert.Equal(active.Id, Assert.Single(list).GenerationId);
    }

    [Fact]
    public async Task GetActiveAsync_NoActive_ReturnsEmptyList()
    {
        await AddGenerationAsync(_user, GenerationStatus.Cancelled);

        Assert.Empty(await CreateService().GetActiveAsync(_user.Id));
    }

    [Theory]
    [InlineData(GenerationStatus.Queued)]
    [InlineData(GenerationStatus.Generating)]
    public async Task CancelAsync_ActiveGeneration_IsCancelledAndSaved(GenerationStatus status)
    {
        var generation = await AddGenerationAsync(_user, status);

        var dto = await CreateService().CancelAsync(generation.Id, _user.Id);

        Assert.Equal(GenerationStatus.Cancelled, dto.Status);
        Assert.Equal(Now.UtcDateTime, dto.FinishedAt);

        var saved = await LoadAsync(generation.Id);
        Assert.Equal(GenerationStatus.Cancelled, saved.Status);
        Assert.Equal(Now.UtcDateTime, saved.FinishedAt);
    }

    [Theory]
    [InlineData(GenerationStatus.Completed)]
    [InlineData(GenerationStatus.Failed)]
    [InlineData(GenerationStatus.Cancelled)]
    public async Task CancelAsync_FinalGeneration_ThrowsConflictAndChangesNothing(GenerationStatus status)
    {
        var generation = await AddGenerationAsync(_user, status);

        await Assert.ThrowsAsync<ConflictException>(() => CreateService().CancelAsync(generation.Id, _user.Id));

        Assert.Equal(status, (await LoadAsync(generation.Id)).Status);
    }

    [Fact]
    public async Task CancelAsync_AnotherUsersGeneration_ThrowsNotFoundAndChangesNothing()
    {
        var generation = await AddGenerationAsync(_otherUser, GenerationStatus.Queued);

        await Assert.ThrowsAsync<NotFoundException>(() => CreateService().CancelAsync(generation.Id, _user.Id));

        Assert.Equal(GenerationStatus.Queued, (await LoadAsync(generation.Id)).Status);
    }

    [Fact]
    public async Task CancelAsync_WorkerCompletesBeforeTheUpdate_ReturnsCompleted()
    {
        var generation = await AddGenerationAsync(_user, GenerationStatus.Generating);
        var service = CreateService(new CompleteBeforeUpdateInterceptor());

        var dto = await service.CancelAsync(generation.Id, _user.Id);

        Assert.Equal(GenerationStatus.Completed, dto.Status);
        Assert.Equal(GenerationStatus.Completed, (await LoadAsync(generation.Id)).Status);
    }

    [Fact]
    public async Task Database_AllowsOnlyOneActiveGenerationPerUser()
    {
        await AddGenerationAsync(_user, GenerationStatus.Queued);

        await Assert.ThrowsAsync<DbUpdateException>(() => AddGenerationAsync(_user, GenerationStatus.Generating));
    }

    private GenerationService CreateService(params IInterceptor[] interceptors) =>
        new(CreateDbContext(interceptors), _time);

    private AppDbContext CreateDbContext(params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .AddInterceptors(interceptors)
            .Options);

    private async Task<Generation> AddGenerationAsync(User user, GenerationStatus status)
    {
        var generation = new Generation
        {
            UserId = user.Id,
            GoalPrompt = "Learn Go",
            KnowledgeLevel = KnowledgeLevel.Beginner,
            HoursPerWeek = 5,
            Status = status,
            CreatedAt = Now.UtcDateTime.AddMinutes(-1),
            StartedAt = status == GenerationStatus.Queued ? null : Now.UtcDateTime.AddSeconds(-30),
            FinishedAt = status is GenerationStatus.Completed or GenerationStatus.Failed or GenerationStatus.Cancelled
                ? Now.UtcDateTime.AddSeconds(-5)
                : null
        };

        await using var db = CreateDbContext();
        db.Generations.Add(generation);
        await db.SaveChangesAsync();
        return generation;
    }

    private async Task<Generation> LoadAsync(Guid id)
    {
        await using var db = CreateDbContext();
        return await db.Generations.AsNoTracking().SingleAsync(g => g.Id == id);
    }

    // Plays the worker: right before the cancel's UPDATE runs, the generation becomes Completed.
    private sealed class CompleteBeforeUpdateInterceptor : DbCommandInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.StartsWith("UPDATE \"Generations\"", StringComparison.Ordinal))
            {
                await using var complete = command.Connection!.CreateCommand();
                complete.CommandText = "UPDATE \"Generations\" SET \"Status\" = 'Completed'";
                await complete.ExecuteNonQueryAsync(cancellationToken);
            }

            return result;
        }
    }
}
