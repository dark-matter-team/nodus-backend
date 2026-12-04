using System.ComponentModel.DataAnnotations;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Nodus.Application.Exceptions;
using Nodus.Application.Generations;
using Nodus.Domain;
using Nodus.Domain.Entities;
using Nodus.Domain.Enums;
using ValidationException = Nodus.Application.Exceptions.ValidationException;

namespace Nodus.Api.Tests;

public sealed class GenerationServiceTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private readonly SqliteTestDatabase _database = new();
    private readonly FakeTimeProvider _time = new(Now);
    private readonly GenerationQueueSignal _signal = new();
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
    public async Task CreateAsync_ValidRequest_QueuesItAndWakesAWorker()
    {
        var dto = await CreateService().CreateAsync(_user.Id, "  Learn Go  ", KnowledgeLevel.Intermediate, 10);

        Assert.Equal(GenerationStatus.Queued, dto.Status);
        Assert.Equal("Learn Go", dto.GoalPrompt);
        Assert.Equal(KnowledgeLevel.Intermediate, dto.KnowledgeLevel);
        Assert.Equal(10, dto.HoursPerWeek);
        Assert.Equal(Now.UtcDateTime, dto.CreatedAt);
        Assert.Null(dto.StartedAt);
        Assert.Null(dto.RoadmapId);

        var saved = await LoadAsync(dto.GenerationId);
        Assert.Equal(_user.Id, saved.UserId);
        Assert.Equal(GenerationStatus.Queued, saved.Status);
        Assert.True(await _signal.WaitAsync(TimeSpan.Zero, CancellationToken.None));
    }

    [Fact]
    public async Task CreateAsync_CreatedAtHasMicroseconds_SameAsTheDatabaseKeeps()
    {
        _time.Advance(TimeSpan.FromTicks(1_234_567));

        var dto = await CreateService().CreateAsync(_user.Id, "Learn Go", KnowledgeLevel.Beginner, 5);

        Assert.Equal(Now.UtcDateTime.AddTicks(1_234_560), dto.CreatedAt);
    }

    public static TheoryData<string?, KnowledgeLevel?, int?> InvalidRequests => new()
    {
        { null, KnowledgeLevel.Beginner, 5 },
        { "   ", KnowledgeLevel.Beginner, 5 },
        { new string('a', FieldLimits.GoalPrompt + 1), KnowledgeLevel.Beginner, 5 },
        { "Learn Go", null, 5 },
        { "Learn Go", (KnowledgeLevel)99, 5 },
        { "Learn Go", KnowledgeLevel.Beginner, null },
        { "Learn Go", KnowledgeLevel.Beginner, FieldLimits.MinHoursPerWeek - 1 },
        { "Learn Go", KnowledgeLevel.Beginner, FieldLimits.MaxHoursPerWeek + 1 },
    };

    [Theory]
    [MemberData(nameof(InvalidRequests))]
    public async Task CreateAsync_InvalidRequest_ThrowsValidationAndQueuesNothing(
        string? goal, KnowledgeLevel? level, int? hoursPerWeek)
    {
        await Assert.ThrowsAsync<ValidationException>(
            () => CreateService().CreateAsync(_user.Id, goal, level, hoursPerWeek));

        Assert.Empty(await CreateService().GetActiveAsync(_user.Id));
        Assert.False(await _signal.WaitAsync(TimeSpan.Zero, CancellationToken.None));
    }

    [Theory]
    [InlineData(GenerationStatus.Queued)]
    [InlineData(GenerationStatus.Generating)]
    public async Task CreateAsync_UserHasAnActiveGeneration_ThrowsConflict(GenerationStatus status)
    {
        var active = await AddGenerationAsync(_user, status);

        await Assert.ThrowsAsync<ConflictException>(
            () => CreateService().CreateAsync(_user.Id, "Learn Rust", KnowledgeLevel.Beginner, 5));

        Assert.Equal(active.Id, Assert.Single(await CreateService().GetActiveAsync(_user.Id)).GenerationId);
    }

    [Fact]
    public async Task CreateAsync_TwoRequestsAtTheSameMoment_SecondGetsConflict()
    {
        // The other request passes the same check and is saved first; the unique index stops this one.
        var service = CreateService(new SaveAnotherActiveFirstInterceptor(_database, _user.Id));

        await Assert.ThrowsAsync<ConflictException>(
            () => service.CreateAsync(_user.Id, "Learn Go", KnowledgeLevel.Beginner, 5));

        Assert.Single(await CreateService().GetActiveAsync(_user.Id));
    }

    [Theory]
    [InlineData(GenerationStatus.Completed)]
    [InlineData(GenerationStatus.Failed)]
    [InlineData(GenerationStatus.Cancelled)]
    public async Task CreateAsync_PreviousGenerationFinished_QueuesANewOne(GenerationStatus status)
    {
        await AddGenerationAsync(_user, status);

        var dto = await CreateService().CreateAsync(_user.Id, "Learn Rust", KnowledgeLevel.Beginner, 5);

        Assert.Equal(GenerationStatus.Queued, dto.Status);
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

    [Fact]
    public async Task CreateAsync_WithinDailyLimit_Succeeds()
    {
        var service = CreateService(options: new GenerationOptions
        {
            DailyLimitPerUser = 2,
            GlobalDailyLimit = 5
        });

        var first = await service.CreateAsync(_user.Id, "Learn Go", KnowledgeLevel.Beginner, 5);
        await service.CancelAsync(first.GenerationId, _user.Id);

        var second = await service.CreateAsync(_user.Id, "Learn Rust", KnowledgeLevel.Beginner, 5);

        Assert.Equal(GenerationStatus.Queued, second.Status);
    }

    [Fact]
    public async Task CreateAsync_WhenUserDailyLimitReached_ThrowsTooManyRequests()
    {
        var service = CreateService(options: new GenerationOptions
        {
            DailyLimitPerUser = 2,
            GlobalDailyLimit = 10
        });

        var first = await service.CreateAsync(_user.Id, "Learn Go", KnowledgeLevel.Beginner, 5);
        await service.CancelAsync(first.GenerationId, _user.Id);

        var second = await service.CreateAsync(_user.Id, "Learn Rust", KnowledgeLevel.Beginner, 5);
        await service.CancelAsync(second.GenerationId, _user.Id);

        await Assert.ThrowsAsync<TooManyRequestsException>(() =>
            service.CreateAsync(_user.Id, "Learn C#", KnowledgeLevel.Beginner, 5));
    }

    [Fact]
    public async Task CreateAsync_WhenGlobalDailyLimitReached_ThrowsTooManyRequests()
    {
        var service = CreateService(options: new GenerationOptions
        {
            DailyLimitPerUser = 5,
            GlobalDailyLimit = 2
        });

        var first = await service.CreateAsync(_user.Id, "Learn Go", KnowledgeLevel.Beginner, 5);
        await service.CancelAsync(first.GenerationId, _user.Id);

        var second = await service.CreateAsync(_user.Id, "Learn Rust", KnowledgeLevel.Beginner, 5);
        await service.CancelAsync(second.GenerationId, _user.Id);

        await Assert.ThrowsAsync<TooManyRequestsException>(() =>
            service.CreateAsync(_otherUser.Id, "Learn Python", KnowledgeLevel.Beginner, 5));
    }

    [Fact]
    public async Task CreateAsync_ResetsDailyLimitOnNextUtcDay()
    {
        var service = CreateService(options: new GenerationOptions
        {
            DailyLimitPerUser = 1,
            GlobalDailyLimit = 1
        });

        var first = await service.CreateAsync(_user.Id, "Learn Go", KnowledgeLevel.Beginner, 5);
        await service.CancelAsync(first.GenerationId, _user.Id);

        await Assert.ThrowsAsync<TooManyRequestsException>(() =>
            service.CreateAsync(_user.Id, "Learn Rust", KnowledgeLevel.Beginner, 5));

        // Advance past 00:00 UTC of the next day (Now is 10:00 UTC, +14h = next day 00:00 UTC).
        _time.Advance(TimeSpan.FromHours(14));

        var nextDay = await service.CreateAsync(_user.Id, "Learn C#", KnowledgeLevel.Beginner, 5);
        Assert.Equal(GenerationStatus.Queued, nextDay.Status);
    }

    [Theory]
    [InlineData(0, 200)]
    [InlineData(-1, 200)]
    [InlineData(10, 0)]
    [InlineData(10, -5)]
    public void GenerationOptions_InvalidDailyLimits_FailValidation(int dailyPerUser, int globalDaily)
    {
        var options = new GenerationOptions
        {
            DailyLimitPerUser = dailyPerUser,
            GlobalDailyLimit = globalDaily
        };

        var results = new List<ValidationResult>();
        var isValid = Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true);

        Assert.False(isValid);
    }

    private GenerationService CreateService(IInterceptor? interceptor = null, GenerationOptions? options = null) =>
        new(
            interceptor is null ? _database.CreateContext() : _database.CreateContext(interceptor),
            _signal,
            _time,
            Options.Create(options ?? new GenerationOptions()));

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

    // Plays a second request at the same moment: right before this save, another active generation is saved.
    private sealed class SaveAnotherActiveFirstInterceptor(SqliteTestDatabase database, Guid userId) : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            await using var other = database.CreateContext();
            other.Generations.Add(new Generation
            {
                UserId = userId,
                GoalPrompt = "Learn Go",
                KnowledgeLevel = KnowledgeLevel.Beginner,
                HoursPerWeek = 5,
                Status = GenerationStatus.Queued
            });
            await other.SaveChangesAsync(cancellationToken);
            return result;
        }
    }
}