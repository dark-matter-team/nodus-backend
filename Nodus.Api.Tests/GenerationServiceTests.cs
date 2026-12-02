using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Time.Testing;
using Nodus.Application.Exceptions;
using Nodus.Application.Generations;
using Nodus.Domain.Entities;
using Nodus.Domain.Enums;

namespace Nodus.Api.Tests;

public sealed class GenerationServiceTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private readonly SqliteTestDatabase _database = new();
    private readonly FakeTimeProvider _time = new(Now);
    private readonly GenerationCancellation _cancellation = new();
    private User _user = null!;
    private User _otherUser = null!;

    public async Task InitializeAsync()
    {
        _user = await _database.AddUserAsync("user");
        _otherUser = await _database.AddUserAsync("other");
    }

    public Task DisposeAsync()
    {
        _database.Dispose();
        return Task.CompletedTask;
    }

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

    [Fact]
    public async Task CancelAsync_RunningGeneration_StopsItsAiCall()
    {
        var generation = await AddGenerationAsync(_user, GenerationStatus.Generating);
        var aiCall = _cancellation.Track(generation.Id);

        await CreateService().CancelAsync(generation.Id, _user.Id);

        Assert.True(aiCall.IsCancellationRequested);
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
        new(_database.CreateContext(interceptors), _cancellation, _time);

    private Task<Generation> AddGenerationAsync(User user, GenerationStatus status) =>
        _database.AddGenerationAsync(user, status, Now.UtcDateTime);

    private Task<Generation> LoadAsync(Guid id) => _database.LoadGenerationAsync(id);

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
