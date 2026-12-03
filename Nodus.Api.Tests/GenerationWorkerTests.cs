using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Nodus.Application.Generations;
using Nodus.Application.Interfaces;
using Nodus.Domain.Entities;
using Nodus.Domain.Enums;
using Nodus.Infrastructure.Generations;

namespace Nodus.Api.Tests;

// The real worker and processor on SQLite, started and stopped the way the host does it.
// One worker loop and no reads while it runs: the shared SQLite connection is not thread-safe.
public sealed class GenerationWorkerTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);

    private readonly SqliteTestDatabase _database = new();
    private readonly Mock<IAiGenerationClient> _ai = new();
    private readonly GenerationQueueSignal _signal = new();
    private ServiceProvider _services = null!;
    private User _user = null!;

    public async Task InitializeAsync()
    {
        _user = await _database.AddUserAsync("user");

        _services = new ServiceCollection()
            .AddLogging()
            .AddScoped<IAppDbContext>(_ => _database.CreateContext())
            .AddSingleton(_ai.Object)
            .AddSingleton(_signal)
            .AddSingleton<TimeProvider>(new FakeTimeProvider(Now))
            .AddSingleton(Options.Create(new GenerationOptions { WorkerCount = 1 }))
            .AddScoped<GenerationProcessor>()
            .AddSingleton<GenerationWorker>()
            .BuildServiceProvider();
    }

    public async Task DisposeAsync()
    {
        await _services.DisposeAsync();
        _database.Dispose();
    }

    [Fact]
    public async Task NewGenerationSignal_WakesTheWorker_GenerationCompletes()
    {
        var aiCalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ai.Setup(a => a.GenerateAsync(It.IsAny<AiGenerationRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                aiCalled.SetResult();
                return new AiGenerationResult(
                    new AiRoadmapDraft("Summary", [], [new AiDraftNode { Id = "a", Title = "a", Description = "d" }]),
                    new AiUsage(1, 1, 0), "test-model", []);
            });
        var worker = _services.GetRequiredService<GenerationWorker>();
        await worker.StartAsync(CancellationToken.None);

        // Queued after the start: only the signal (not the 30 s poll) can wake the worker within the wait limit.
        var generation = await _database.AddGenerationAsync(_user, GenerationStatus.Queued, Now.UtcDateTime);
        _signal.Notify();
        await aiCalled.Task.WaitAsync(WaitLimit);
        // The stop waits for the running generation: the AI has answered, so it is saved, not put back.
        await worker.StopAsync(CancellationToken.None);

        var saved = await _database.LoadGenerationAsync(generation.Id);
        Assert.Equal(GenerationStatus.Completed, saved.Status);
        Assert.NotNull(saved.RoadmapId);
    }

    [Fact]
    public async Task Start_LeavesAnotherInstancesRunningGenerationAlone()
    {
        // Started 30 s ago on another server instance, which is still running it.
        var running = await _database.AddGenerationAsync(
            await _database.AddUserAsync("other"), GenerationStatus.Generating, Now.UtcDateTime, startedAt: Now.UtcDateTime.AddSeconds(-30));
        var aiCalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ai.Setup(a => a.GenerateAsync(It.IsAny<AiGenerationRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                aiCalled.SetResult();
                return new AiGenerationResult(
                    new AiRoadmapDraft("Summary", [], [new AiDraftNode { Id = "a", Title = "a", Description = "d" }]),
                    new AiUsage(1, 1, 0), "test-model", []);
            });
        await _database.AddGenerationAsync(_user, GenerationStatus.Queued, Now.UtcDateTime);
        var worker = _services.GetRequiredService<GenerationWorker>();

        // The worker has started once it has taken the queued generation.
        await worker.StartAsync(CancellationToken.None);
        await aiCalled.Task.WaitAsync(WaitLimit);
        await worker.StopAsync(CancellationToken.None);

        Assert.Equal(GenerationStatus.Generating, (await _database.LoadGenerationAsync(running.Id)).Status);
    }

    [Fact]
    public async Task GracefulStop_DuringTheAiCall_PutsTheGenerationBackInTheQueue()
    {
        var generation = await _database.AddGenerationAsync(_user, GenerationStatus.Queued, Now.UtcDateTime);
        var aiStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ai.Setup(a => a.GenerateAsync(It.IsAny<AiGenerationRequest>(), It.IsAny<CancellationToken>()))
            .Returns<AiGenerationRequest, CancellationToken>(async (_, cancellationToken) =>
            {
                aiStarted.SetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
                throw new InvalidOperationException("unreachable");
            });
        var worker = _services.GetRequiredService<GenerationWorker>();

        await worker.StartAsync(CancellationToken.None);
        await aiStarted.Task.WaitAsync(WaitLimit);
        await worker.StopAsync(CancellationToken.None);

        var saved = await _database.LoadGenerationAsync(generation.Id);
        Assert.Equal(GenerationStatus.Queued, saved.Status);
        Assert.Null(saved.StartedAt);
    }
}
