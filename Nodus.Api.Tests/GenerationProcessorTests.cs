using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Nodus.Application.Generations;
using Nodus.Domain.Entities;
using Nodus.Domain.Enums;

namespace Nodus.Api.Tests;

public sealed class GenerationProcessorTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private readonly SqliteTestDatabase _database = new();
    private readonly FakeTimeProvider _time = new(Now);
    private readonly GenerationOptions _options = new();
    private readonly Mock<IAiGenerationClient> _ai = new();
    private User _user = null!;

    public async Task InitializeAsync() => _user = await _database.AddUserAsync("user");

    public Task DisposeAsync()
    {
        _database.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task ProcessNextAsync_EmptyQueue_ReturnsFalse()
    {
        await _database.AddGenerationAsync(_user, GenerationStatus.Completed, Now.UtcDateTime);

        Assert.False(await CreateProcessor().ProcessNextAsync(CancellationToken.None));
        _ai.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ProcessNextAsync_Queued_IsCompletedWithItsTree()
    {
        var generation = await _database.AddGenerationAsync(_user, GenerationStatus.Queued, Now.UtcDateTime);
        AiReturns(Result());

        Assert.True(await CreateProcessor().ProcessNextAsync(CancellationToken.None));

        var saved = await _database.LoadGenerationAsync(generation.Id);
        Assert.Equal(GenerationStatus.Completed, saved.Status);
        Assert.Equal(Now.UtcDateTime, saved.StartedAt);
        Assert.Equal(Now.UtcDateTime, saved.FinishedAt);
        Assert.Equal("test-model", saved.Model);
        Assert.Equal(1200, saved.InputTokens);
        Assert.Equal(3400, saved.OutputTokens);
        Assert.Null(saved.Error);

        await using var db = _database.CreateContext();
        var roadmap = await db.Roadmaps.Include(r => r.Nodes).SingleAsync();
        Assert.Equal(roadmap.Id, saved.RoadmapId);
        Assert.Equal(_user.Id, roadmap.OwnerId);
        Assert.Equal(2, roadmap.Nodes.Count);

        _ai.Verify(a => a.GenerateAsync(
            It.Is<AiGenerationRequest>(r =>
                r.Goal == "Learn Go" && r.KnowledgeLevel == KnowledgeLevel.Beginner && r.HoursPerWeek == 5
                // The AI service logs it as X-Request-Id, so one generation can be followed in both services.
                && r.RequestId == generation.Id),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ProcessNextAsync_TakesTheOldestFirst()
    {
        var otherUser = await _database.AddUserAsync("other");
        var older = await _database.AddGenerationAsync(
            otherUser, GenerationStatus.Queued, Now.UtcDateTime, createdAt: Now.UtcDateTime.AddMinutes(-5));
        var newer = await _database.AddGenerationAsync(
            _user, GenerationStatus.Queued, Now.UtcDateTime, createdAt: Now.UtcDateTime.AddMinutes(-1));
        AiReturns(Result());

        await CreateProcessor().ProcessNextAsync(CancellationToken.None);

        Assert.Equal(GenerationStatus.Completed, (await _database.LoadGenerationAsync(older.Id)).Status);
        Assert.Equal(GenerationStatus.Queued, (await _database.LoadGenerationAsync(newer.Id)).Status);
    }

    [Fact]
    public async Task ProcessNextAsync_AiError_FailsWithItsMessage()
    {
        var generation = await _database.AddGenerationAsync(_user, GenerationStatus.Queued, Now.UtcDateTime);
        _ai.Setup(a => a.GenerateAsync(It.IsAny<AiGenerationRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AiGenerationException("The AI service is temporarily unavailable."));

        await CreateProcessor().ProcessNextAsync(CancellationToken.None);

        var saved = await _database.LoadGenerationAsync(generation.Id);
        Assert.Equal(GenerationStatus.Failed, saved.Status);
        Assert.Equal("The AI service is temporarily unavailable.", saved.Error);
        Assert.Equal(Now.UtcDateTime, saved.FinishedAt);
        Assert.Null(saved.RoadmapId);
    }

    [Fact]
    public async Task ProcessNextAsync_UnexpectedError_FailsWithASafeMessage()
    {
        var generation = await _database.AddGenerationAsync(_user, GenerationStatus.Queued, Now.UtcDateTime);
        _ai.Setup(a => a.GenerateAsync(It.IsAny<AiGenerationRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("connection string with secrets"));

        await CreateProcessor().ProcessNextAsync(CancellationToken.None);

        var saved = await _database.LoadGenerationAsync(generation.Id);
        Assert.Equal(GenerationStatus.Failed, saved.Status);
        Assert.Equal(GenerationProcessor.UnexpectedError, saved.Error);
    }

    [Fact]
    public async Task ProcessNextAsync_Timeout_Fails()
    {
        var generation = await _database.AddGenerationAsync(_user, GenerationStatus.Queued, Now.UtcDateTime);
        var aiStarted = AiWaitsForCancellation();

        var processing = CreateProcessor().ProcessNextAsync(CancellationToken.None);
        await aiStarted;
        _time.Advance(TimeSpan.FromSeconds(_options.TimeoutSeconds));
        await processing;

        var saved = await _database.LoadGenerationAsync(generation.Id);
        Assert.Equal(GenerationStatus.Failed, saved.Status);
        Assert.Equal(GenerationProcessor.TimeoutError, saved.Error);
    }

    [Fact]
    public async Task ProcessNextAsync_ServerStops_PutsItBackInTheQueue()
    {
        var generation = await _database.AddGenerationAsync(_user, GenerationStatus.Queued, Now.UtcDateTime);
        var aiStarted = AiWaitsForCancellation();
        using var stopping = new CancellationTokenSource();

        var processing = CreateProcessor().ProcessNextAsync(stopping.Token);
        await aiStarted;
        await stopping.CancelAsync();
        await processing;

        var saved = await _database.LoadGenerationAsync(generation.Id);
        Assert.Equal(GenerationStatus.Queued, saved.Status);
        Assert.Null(saved.StartedAt);
    }

    [Fact]
    public async Task ProcessNextAsync_UserCancelsDuringTheAiCall_EndsCancelledWithoutATree()
    {
        var generation = await _database.AddGenerationAsync(_user, GenerationStatus.Queued, Now.UtcDateTime);
        var aiStarted = AiWaitsForCancellation();
        await using var db = _database.CreateContext();
        var service = new GenerationService(db, new GenerationQueueSignal(), _time, new GenerationLimiter(db, _time, Options.Create(new GenerationOptions())));

        var processing = CreateProcessor().ProcessNextAsync(CancellationToken.None);
        await aiStarted;
        await service.CancelAsync(generation.Id, _user.Id);
        // The cancel only changes the status; the worker sees it at its next check and stops the AI call.
        _time.Advance(TimeSpan.FromSeconds(_options.CancelCheckSeconds));
        await processing.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(GenerationStatus.Cancelled, (await _database.LoadGenerationAsync(generation.Id)).Status);
        await AssertNoRoadmapsAsync();
    }

    [Fact]
    public async Task ProcessNextAsync_StillGenerating_AiCallIsNotStoppedByTheStatusChecks()
    {
        var generation = await _database.AddGenerationAsync(_user, GenerationStatus.Queued, Now.UtcDateTime);
        var checksDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ai.Setup(a => a.GenerateAsync(It.IsAny<AiGenerationRequest>(), It.IsAny<CancellationToken>()))
            .Returns<AiGenerationRequest, CancellationToken>(async (_, cancellationToken) =>
            {
                await checksDone.Task.WaitAsync(cancellationToken);
                return Result();
            });

        var processing = CreateProcessor().ProcessNextAsync(CancellationToken.None);
        // A few status checks pass while the AI works; the generation is still Generating, so nothing stops it.
        for (var i = 0; i < 3; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(_options.CancelCheckSeconds));
            await Task.Delay(50);
        }
        checksDone.SetResult();
        await processing;

        Assert.Equal(GenerationStatus.Completed, (await _database.LoadGenerationAsync(generation.Id)).Status);
    }

    [Fact]
    public async Task ProcessNextAsync_UserCancelsJustBeforeTheSave_TreeIsNotSaved()
    {
        var generation = await _database.AddGenerationAsync(_user, GenerationStatus.Queued, Now.UtcDateTime);
        _ai.Setup(a => a.GenerateAsync(It.IsAny<AiGenerationRequest>(), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                // The AI answers, but the cancel reaches the database first.
                await SetStatusAsync(generation.Id, GenerationStatus.Cancelled);
                return Result();
            });

        await CreateProcessor().ProcessNextAsync(CancellationToken.None);

        Assert.Equal(GenerationStatus.Cancelled, (await _database.LoadGenerationAsync(generation.Id)).Status);
        await AssertNoRoadmapsAsync();
    }

    [Fact]
    public async Task ProcessNextAsync_UserCancelsRightAfterTheClaim_AiIsNotCalled()
    {
        var generation = await _database.AddGenerationAsync(_user, GenerationStatus.Queued, Now.UtcDateTime);

        await CreateProcessor(new CancelAfterClaimInterceptor()).ProcessNextAsync(CancellationToken.None);

        Assert.Equal(GenerationStatus.Cancelled, (await _database.LoadGenerationAsync(generation.Id)).Status);
        _ai.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task FailInterruptedAsync_FailsOnlyGeneratingStartedBeforeTheCutoff()
    {
        var cutoff = Now.UtcDateTime.AddMinutes(-5);
        var interrupted = await _database.AddGenerationAsync(
            _user, GenerationStatus.Generating, Now.UtcDateTime, startedAt: cutoff.AddSeconds(-1));
        var running = await _database.AddGenerationAsync(
            await _database.AddUserAsync("running"), GenerationStatus.Generating, Now.UtcDateTime, startedAt: cutoff);
        var queued = await _database.AddGenerationAsync(
            await _database.AddUserAsync("queued"), GenerationStatus.Queued, Now.UtcDateTime);

        var failed = await CreateProcessor().FailInterruptedAsync(cutoff, CancellationToken.None);

        Assert.Equal(1, failed);
        var saved = await _database.LoadGenerationAsync(interrupted.Id);
        Assert.Equal(GenerationStatus.Failed, saved.Status);
        Assert.Equal(GenerationProcessor.InterruptedError, saved.Error);
        Assert.Equal(Now.UtcDateTime, saved.FinishedAt);
        Assert.Equal(GenerationStatus.Generating, (await _database.LoadGenerationAsync(running.Id)).Status);
        Assert.Equal(GenerationStatus.Queued, (await _database.LoadGenerationAsync(queued.Id)).Status);
    }

    private GenerationProcessor CreateProcessor(params IInterceptor[] interceptors) => new(
        _database.CreateContext(interceptors),
        _ai.Object,
        Options.Create(_options),
        _time,
        NullLogger<GenerationProcessor>.Instance);

    private void AiReturns(AiGenerationResult result) =>
        _ai.Setup(a => a.GenerateAsync(It.IsAny<AiGenerationRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(result);

    /// <summary>The AI call runs until it is cancelled; the returned task completes when it has started.</summary>
    private Task AiWaitsForCancellation()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ai.Setup(a => a.GenerateAsync(It.IsAny<AiGenerationRequest>(), It.IsAny<CancellationToken>()))
            .Returns<AiGenerationRequest, CancellationToken>(async (_, cancellationToken) =>
            {
                started.SetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
                throw new InvalidOperationException("unreachable");
            });
        return started.Task;
    }

    private async Task SetStatusAsync(Guid generationId, GenerationStatus status)
    {
        await using var db = _database.CreateContext();
        await db.Generations.Where(g => g.Id == generationId)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.Status, status));
    }

    private async Task AssertNoRoadmapsAsync()
    {
        await using var db = _database.CreateContext();
        Assert.Equal(0, await db.Roadmaps.CountAsync());
    }

    private static AiGenerationResult Result() => new(
        new AiRoadmapDraft("Summary", ["Go"], [Node("basics"), Node("http", "basics")]),
        new AiUsage(1200, 3400, 2),
        "test-model",
        []);

    private static AiDraftNode Node(string id, params string[] prerequisites) => new()
    {
        Id = id,
        Title = id,
        Description = "d",
        Prerequisites = prerequisites,
        EstimatedHours = 2,
    };

    // Plays the user: the cancel lands right after a worker took the generation, before it starts the AI call.
    private sealed class CancelAfterClaimInterceptor : DbCommandInterceptor
    {
        private bool _claimed;

        public override async ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default)
        {
            // The first UPDATE of the processor is the claim (Queued -> Generating).
            if (!_claimed && command.CommandText.StartsWith("UPDATE \"Generations\"", StringComparison.Ordinal))
            {
                _claimed = true;
                await using var cancel = command.Connection!.CreateCommand();
                cancel.CommandText = "UPDATE \"Generations\" SET \"Status\" = 'Cancelled'";
                await cancel.ExecuteNonQueryAsync(cancellationToken);
            }

            return result;
        }
    }
}
