using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Nodus.Application.Generations;
using Nodus.Domain.Enums;
using Nodus.Infrastructure;
using Nodus.Infrastructure.AiGeneration;

namespace Nodus.Api.Tests;

/// <summary>
/// The AI service client (Ai:Mode = Remote) through the real DI setup, retries included,
/// with a fake HTTP handler in place of the network. Rules: ai-service-contract.md.
/// </summary>
public class RemoteAiGenerationClientTests
{
    private const string ApiKey = "test-key";
    private static readonly Guid GenerationId = Guid.Parse("4f0c2d1e-9b8a-4c7d-a6e5-f4d3c2b1a090");

    private static readonly AiGenerationRequest Request =
        new AiGenerationRequest("Стати backend-розробником", KnowledgeLevel.Intermediate, 6, "uk", true) { RequestId = GenerationId };

    private const string ValidBody = """
        {
          "summary": "From zero to a junior backend developer.",
          "tags": ["csharp", "backend"],
          "nodes": [
            { "id": "csharp-basics", "title": "C# basics", "description": "Types and methods.", "why": "Everything builds on it.",
              "status": "known", "prerequisites": [], "estimated_hours": 6, "category": "theory",
              "steps": ["Install the SDK", "Write a console app"],
              "resources": [{ "title": "C# docs", "url": "https://learn.microsoft.com/dotnet/csharp/", "type": "docs", "free": true }] },
            { "id": "sql", "title": "SQL", "description": "Queries.", "why": "Data lives there.",
              "status": "refresh", "prerequisites": ["csharp-basics"], "estimated_hours": 8, "category": "practice",
              "steps": ["SELECT", "JOIN"], "resources": [] },
            { "id": "web-api", "title": "Web API", "description": "ASP.NET Core.", "why": "The job.",
              "status": "todo", "prerequisites": ["csharp-basics", "sql"], "estimated_hours": 12, "category": "project",
              "steps": ["Build a CRUD API"], "resources": [], "unknown_field": "ignored" }
          ],
          "usage": { "input_tokens": 12000, "output_tokens": 6000, "web_searches": 4 },
          "model": "gemini-3.6-flash",
          "warnings": ["Removed broken links: 2"],
          "added_later": true
        }
        """;

    [Fact]
    public async Task Ok_ReturnsTheDraft_AndSendsTheContractRequest()
    {
        var handler = new FakeHandler((_, _) => Json(HttpStatusCode.OK, ValidBody));

        var result = await CreateClient(handler).GenerateAsync(Request, CancellationToken.None);

        var sent = Assert.Single(handler.Calls);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal("http://ai.test/v1/generate", sent.Uri);
        Assert.Equal(ApiKey, sent.ApiKey);
        Assert.Equal(GenerationId.ToString(), sent.RequestId);
        using (var body = JsonDocument.Parse(sent.Body))
        {
            var root = body.RootElement;
            Assert.Equal("Стати backend-розробником", root.GetProperty("goal").GetString());
            Assert.Equal("intermediate", root.GetProperty("knowledge_level").GetString());
            Assert.Equal(6, root.GetProperty("hours_per_week").GetInt32());
            Assert.Equal("uk", root.GetProperty("language").GetString());
            Assert.True(root.GetProperty("free_resources_only").GetBoolean());
            Assert.False(root.TryGetProperty("request_id", out _));
        }

        Assert.Equal("From zero to a junior backend developer.", result.Draft.Summary);
        Assert.Equal(["csharp", "backend"], result.Draft.Tags);
        var nodes = result.Draft.Nodes.ToDictionary(n => n.Id);
        Assert.Equal(AiNodeStatus.Known, nodes["csharp-basics"].Status);
        Assert.Equal(AiNodeStatus.Refresh, nodes["sql"].Status);
        Assert.Equal(AiNodeCategory.Project, nodes["web-api"].Category);
        Assert.Equal(["csharp-basics", "sql"], nodes["web-api"].Prerequisites);
        Assert.Equal(8, nodes["sql"].EstimatedHours);
        Assert.Equal("Everything builds on it.", nodes["csharp-basics"].Why);
        Assert.Equal(new AiDraftResource("C# docs", "https://learn.microsoft.com/dotnet/csharp/", "docs", true),
            Assert.Single(nodes["csharp-basics"].Resources));
        Assert.Equal(new AiUsage(12000, 6000, 4), result.Usage);
        Assert.Equal("gemini-3.6-flash", result.Model);
        Assert.Equal(["Removed broken links: 2"], result.Warnings);

        // The draft maps to a tree as before.
        var roadmap = AiRoadmapMapper.ToEntity(result.Draft, Guid.NewGuid(), Request.Goal, Request.KnowledgeLevel, 6);
        Assert.Equal(3, roadmap.Nodes.Count);
    }

    [Fact]
    public async Task NoRequestId_AFreshOneIsSent()
    {
        var handler = new FakeHandler((_, _) => Json(HttpStatusCode.OK, ValidBody));

        await CreateClient(handler).GenerateAsync(Request with { RequestId = null }, CancellationToken.None);

        Assert.True(Guid.TryParse(Assert.Single(handler.Calls).RequestId, out var id));
        Assert.NotEqual(Guid.Empty, id);
    }

    [Fact]
    public async Task ServiceUnavailable_ShowsTheServiceError_WithoutRetry()
    {
        var handler = new FakeHandler((_, _) => Json(HttpStatusCode.ServiceUnavailable,
            """{"error": "The AI could not build a valid roadmap. Please try again."}"""));

        var e = await Assert.ThrowsAsync<AiGenerationException>(() =>
            CreateClient(handler).GenerateAsync(Request, CancellationToken.None));

        Assert.Equal("The AI could not build a valid roadmap. Please try again.", e.Message);
        Assert.Single(handler.Calls);
    }

    [Fact]
    public async Task ServiceUnavailable_WithoutErrorText_ShowsAGenericMessage()
    {
        var handler = new FakeHandler((_, _) => Json(HttpStatusCode.ServiceUnavailable, "<html>Bad gateway</html>"));

        var e = await Assert.ThrowsAsync<AiGenerationException>(() =>
            CreateClient(handler).GenerateAsync(Request, CancellationToken.None));

        Assert.Equal(RemoteAiGenerationClient.UnavailableError, e.Message);
        Assert.Single(handler.Calls);
    }

    [Fact]
    public async Task ShortTooManyRequests_IsRetriedOnce_WithTheSameRequestId()
    {
        var handler = new FakeHandler((_, call) => call == 1
            ? Busy(retryAfterSeconds: 0)
            : Json(HttpStatusCode.OK, ValidBody));

        var result = await CreateClient(handler).GenerateAsync(Request, CancellationToken.None);

        Assert.Equal(3, result.Draft.Nodes.Count);
        Assert.Equal(2, handler.Calls.Count);
        Assert.All(handler.Calls, c => Assert.Equal(GenerationId.ToString(), c.RequestId));
        Assert.Equal(handler.Calls[0].Body, handler.Calls[1].Body);
    }

    [Fact]
    public async Task TooManyRequests_Twice_FailsAsBusy()
    {
        var handler = new FakeHandler((_, _) => Busy(retryAfterSeconds: 0));

        var e = await Assert.ThrowsAsync<AiGenerationException>(() =>
            CreateClient(handler).GenerateAsync(Request, CancellationToken.None));

        Assert.Equal(RemoteAiGenerationClient.BusyError, e.Message);
        Assert.Equal(2, handler.Calls.Count);
    }

    [Theory]
    [InlineData(31)]
    [InlineData(null)]
    public async Task TooManyRequests_WithALongOrNoRetryAfter_IsNotRetried(int? retryAfterSeconds)
    {
        var handler = new FakeHandler((_, _) => Busy(retryAfterSeconds));

        var e = await Assert.ThrowsAsync<AiGenerationException>(() =>
            CreateClient(handler).GenerateAsync(Request, CancellationToken.None));

        Assert.Equal(RemoteAiGenerationClient.BusyError, e.Message);
        Assert.Single(handler.Calls);
    }

    [Fact]
    public async Task NoResponse_IsRetriedOnce()
    {
        var handler = new FakeHandler((_, call) => call == 1
            ? throw new HttpRequestException("Connection refused")
            : Json(HttpStatusCode.OK, ValidBody));

        var result = await CreateClient(handler).GenerateAsync(Request, CancellationToken.None);

        Assert.Equal(3, result.Draft.Nodes.Count);
        Assert.Equal(2, handler.Calls.Count);
    }

    [Fact]
    public async Task NoResponse_Twice_FailsWithAGenericMessage()
    {
        var handler = new FakeHandler((_, _) => ConnectionRefused());

        var e = await Assert.ThrowsAsync<AiGenerationException>(() =>
            CreateClient(handler).GenerateAsync(Request, CancellationToken.None));

        Assert.Equal(RemoteAiGenerationClient.UnavailableError, e.Message);
        Assert.IsType<HttpRequestException>(e.InnerException);
        Assert.Equal(2, handler.Calls.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, """{"error": "goal: 1 to 500 characters."}""")]
    [InlineData(HttpStatusCode.Unauthorized, """{"error": "Invalid or missing API key."}""")]
    [InlineData(HttpStatusCode.InternalServerError, """{"error": "Unexpected error in the AI service."}""")]
    [InlineData(HttpStatusCode.NotFound, "")]
    public async Task OtherErrors_FailWithAGenericMessage_WithoutRetry(HttpStatusCode status, string body)
    {
        var handler = new FakeHandler((_, _) => Json(status, body));

        var e = await Assert.ThrowsAsync<AiGenerationException>(() =>
            CreateClient(handler).GenerateAsync(Request, CancellationToken.None));

        Assert.Equal(RemoteAiGenerationClient.UnavailableError, e.Message);
        Assert.Single(handler.Calls);
    }

    [Fact]
    public async Task Timeout_FailsAsTooLong_WithoutRetry()
    {
        var handler = new FakeHandler(async (ct, _) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var e = await Assert.ThrowsAsync<AiGenerationException>(() =>
            CreateClient(handler, timeoutSeconds: 1).GenerateAsync(Request, CancellationToken.None));

        Assert.Equal(RemoteAiGenerationClient.TimeoutError, e.Message);
        Assert.Single(handler.Calls);
    }

    [Fact]
    public async Task Cancel_AbortsTheCall_AndIsNotAnAiError()
    {
        using var cts = new CancellationTokenSource();
        var aborted = new TaskCompletionSource();
        var handler = new FakeHandler(async (ct, _) =>
        {
            await cts.CancelAsync();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            }
            catch (OperationCanceledException)
            {
                aborted.SetResult();
                throw;
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var e = await Record.ExceptionAsync(() => CreateClient(handler).GenerateAsync(Request, cts.Token));

        Assert.IsAssignableFrom<OperationCanceledException>(e);
        Assert.True(aborted.Task.IsCompleted, "the HTTP call was not aborted");
        Assert.Single(handler.Calls);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"summary": "s", "tags": [], "nodes": [{"id": "a", "title": "A", "description": "d", "status": "maybe"}]}""")]
    [InlineData("""{"summary": null, "tags": [], "nodes": []}""")]
    [InlineData("""{"tags": [], "nodes": []}""")]
    [InlineData("""{"summary": "s", "tags": [], "nodes": [{"id": "a", "description": "no title"}]}""")]
    [InlineData("""{"summary": "s", "tags": [null], "nodes": [{"id": "a", "title": "A", "description": "d"}, {"id": "b", "title": "B", "description": "d"}, {"id": "c", "title": "C", "description": "d"}]}""")]
    [InlineData("""{"summary": "s", "tags": [], "nodes": [{"id": "a", "title": "A", "description": "d", "resources": [null]}, {"id": "b", "title": "B", "description": "d"}, {"id": "c", "title": "C", "description": "d"}]}""")]
    [InlineData("""{"summary": "s", "tags": [], "nodes": [null, {"id": "b", "title": "B", "description": "d"}, {"id": "c", "title": "C", "description": "d"}]}""")]
    public async Task ResponseOutOfContract_FailsTheGeneration(string body)
    {
        var handler = new FakeHandler((_, _) => Json(HttpStatusCode.OK, body));

        var e = await Assert.ThrowsAsync<AiGenerationException>(() =>
            CreateClient(handler).GenerateAsync(Request, CancellationToken.None));

        Assert.Equal(RemoteAiGenerationClient.InvalidResponseError, e.Message);
        Assert.Single(handler.Calls);
    }

    [Fact]
    public async Task DraftBreakingTheRules_FailsTheGeneration()
    {
        // Valid JSON, but the prerequisites form a cycle: the mapper must never see it.
        var body = ValidBody.Replace("\"prerequisites\": [], \"estimated_hours\": 6", "\"prerequisites\": [\"web-api\"], \"estimated_hours\": 6");
        Assert.NotEqual(ValidBody, body);
        var handler = new FakeHandler((_, _) => Json(HttpStatusCode.OK, body));

        var e = await Assert.ThrowsAsync<AiGenerationException>(() =>
            CreateClient(handler).GenerateAsync(Request, CancellationToken.None));

        Assert.Equal(RemoteAiGenerationClient.InvalidResponseError, e.Message);
    }

    [Fact]
    public async Task AtMostMaxConcurrentRequests_RunAtTheSameTime()
    {
        var release = new TaskCompletionSource();
        var running = 0;
        var maxRunning = 0;
        var handler = new FakeHandler(async (_, _) =>
        {
            var now = Interlocked.Increment(ref running);
            InterlockedMax(ref maxRunning, now);
            await release.Task;
            Interlocked.Decrement(ref running);
            return Json(HttpStatusCode.OK, ValidBody);
        });
        var client = CreateClient(handler, maxConcurrentRequests: 2);

        var calls = Enumerable.Range(0, 3).Select(_ => client.GenerateAsync(Request, CancellationToken.None)).ToList();
        await WaitUntil(() => handler.Calls.Count == 2);
        await Task.Delay(200);
        Assert.Equal(2, handler.Calls.Count);

        release.SetResult();
        await Task.WhenAll(calls);

        Assert.Equal(3, handler.Calls.Count);
        Assert.Equal(2, maxRunning);
    }

    [Fact]
    public void RemoteMode_WithoutBaseUrlOrKey_FailsAtStartup()
    {
        var provider = new ServiceCollection().AddLogging()
            .AddInfrastructure(Config(new() { ["Ai:Mode"] = "Remote" }))
            .BuildServiceProvider();

        var e = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<AiOptions>>().Value);

        Assert.Contains(e.Failures, f => f.Contains("Ai:BaseUrl"));
        Assert.Contains(e.Failures, f => f.Contains("Ai:ApiKey"));
    }

    [Fact]
    public void ModeSwitch_PicksTheClient()
    {
        IAiGenerationClient Resolve(Dictionary<string, string?> values) =>
            new ServiceCollection().AddLogging().AddInfrastructure(Config(values))
                .BuildServiceProvider().GetRequiredService<IAiGenerationClient>();

        Assert.IsType<EmbeddedAiGenerationClient>(Resolve(new() { ["Agent:Provider"] = "Fake" }));
        Assert.IsType<EmbeddedAiGenerationClient>(Resolve(new() { ["Agent:Provider"] = "Fake", ["Ai:Mode"] = "Embedded" }));
        // Remote needs no model keys in the backend: the AI service has them.
        Assert.IsType<RemoteAiGenerationClient>(Resolve(new()
        {
            ["Ai:Mode"] = "Remote", ["Ai:BaseUrl"] = "http://ai.test", ["Ai:ApiKey"] = ApiKey,
        }));
    }

    private static IAiGenerationClient CreateClient(FakeHandler handler, int timeoutSeconds = 30, int maxConcurrentRequests = 2)
    {
        var services = new ServiceCollection().AddLogging().AddInfrastructure(Config(new()
        {
            ["Ai:Mode"] = "Remote",
            ["Ai:BaseUrl"] = "http://ai.test",
            ["Ai:ApiKey"] = ApiKey,
            ["Ai:TimeoutSeconds"] = timeoutSeconds.ToString(),
            ["Ai:MaxConcurrentRequests"] = maxConcurrentRequests.ToString(),
            ["Ai:ConnectionRetryDelaySeconds"] = "0",
        }));
        services.ConfigureHttpClientDefaults(b => b.ConfigurePrimaryHttpMessageHandler(() => handler));

        return services.BuildServiceProvider().GetRequiredService<IAiGenerationClient>();
    }

    private static IConfiguration Config(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Busy(int? retryAfterSeconds)
    {
        var response = Json(HttpStatusCode.TooManyRequests, """{"error": "The AI is busy, try again later."}""");
        if (retryAfterSeconds is { } seconds)
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
        return response;
    }

    private static HttpResponseMessage ConnectionRefused() => throw new HttpRequestException("Connection refused (10.0.0.5:8080)");

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
            await Task.Delay(50);
        Assert.True(condition());
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while ((current = Volatile.Read(ref target)) < value
               && Interlocked.CompareExchange(ref target, value, current) != current)
        {
        }
    }

    private sealed record SentRequest(HttpMethod Method, string Uri, string? ApiKey, string? RequestId, string Body);

    /// <summary>Records every request (copied at send time) and answers with the given function; call numbers start at 1.</summary>
    private sealed class FakeHandler(Func<CancellationToken, int, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        private readonly ConcurrentQueue<SentRequest> _calls = new();

        public FakeHandler(Func<CancellationToken, int, HttpResponseMessage> respond)
            : this((ct, call) => Task.FromResult(respond(ct, call)))
        {
        }

        public List<SentRequest> Calls => _calls.ToList();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            _calls.Enqueue(new SentRequest(
                request.Method,
                request.RequestUri!.ToString(),
                request.Headers.TryGetValues(RemoteAiGenerationClient.ApiKeyHeader, out var key) ? key.Single() : null,
                request.Headers.TryGetValues(RemoteAiGenerationClient.RequestIdHeader, out var id) ? id.Single() : null,
                body));

            return await respond(cancellationToken, _calls.Count);
        }
    }
}
