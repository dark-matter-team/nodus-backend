using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Nodus.Application.Generations;
using Nodus.Domain.Enums;
using Polly.RateLimiting;

namespace Nodus.Infrastructure.AiGeneration;

/// <summary>
/// Calls the separate AI service: POST /v1/generate (ai-service-contract.md). Retries are set up in
/// <see cref="RemoteAiGenerationSetup"/>; this class sends the request and turns every answer into a draft
/// or an <see cref="AiGenerationException"/> with a message that is safe to show.
/// </summary>
public sealed class RemoteAiGenerationClient(HttpClient http, ILogger<RemoteAiGenerationClient> logger) : IAiGenerationClient
{
    public const string ApiKeyHeader = "X-Api-Key";
    public const string RequestIdHeader = "X-Request-Id";
    public const string GeneratePath = "v1/generate";

    // Safe to show to the user.
    public const string UnavailableError = "The AI service is temporarily unavailable. Please try again in a minute.";
    public const string BusyError = "The AI is busy, try again later.";
    public const string TimeoutError = "Generation took too long, try again.";
    public const string InvalidResponseError = "The AI returned a roadmap that could not be used. Please try again.";

    private const int MaxLoggedBodyLength = 4000;

    /// <summary>The service's JSON: snake_case, enums as lowercase strings; nulls and missing required fields are errors.</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false) },
    };

    public async Task<AiGenerationResult> GenerateAsync(AiGenerationRequest request, CancellationToken cancellationToken)
    {
        var requestId = (request.RequestId ?? Guid.NewGuid()).ToString();
        using var scope = logger.BeginScope(new Dictionary<string, object> { ["RequestId"] = requestId });

        using var message = new HttpRequestMessage(HttpMethod.Post, GeneratePath)
        {
            Content = JsonContent.Create(
                new GenerateRequest(request.Goal, request.KnowledgeLevel, request.HoursPerWeek, request.Language, request.FreeResourcesOnly),
                options: Json),
        };
        message.Headers.Add(RequestIdHeader, requestId);

        var started = Stopwatch.GetTimestamp();
        HttpResponseMessage response;
        try
        {
            // The body is read inside the timeout too (ResponseContentRead).
            response = await http.SendAsync(message, HttpCompletionOption.ResponseContentRead, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The user cancelled or the server is stopping: the caller decides what that means.
            throw;
        }
        catch (OperationCanceledException ex)
        {
            // HttpClient.Timeout (Ai:TimeoutSeconds): the service did not keep its 180 s budget. No retry, it would double the wait.
            logger.LogError(ex, "AI service did not answer {RequestId} within the timeout", requestId);
            throw new AiGenerationException(TimeoutError, ex);
        }
        catch (RateLimiterRejectedException ex)
        {
            // Too many generations waiting for a free call slot in this backend instance.
            logger.LogWarning(ex, "AI call {RequestId} rejected: too many calls waiting", requestId);
            throw new AiGenerationException(BusyError, ex);
        }
        catch (HttpRequestException ex)
        {
            // No response even after the one retry (connection refused, the service is restarting...). Details only in the log.
            logger.LogError(ex, "AI service unreachable for {RequestId}", requestId);
            throw new AiGenerationException(UnavailableError, ex);
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            var seconds = Stopwatch.GetElapsedTime(started).TotalSeconds;

            if (response.IsSuccessStatusCode)
                return ReadResult(body, requestId, seconds);

            var error = ReadError(body);
            switch (response.StatusCode)
            {
                case HttpStatusCode.ServiceUnavailable:
                    // The service already tried its fallback models and the fix retry: its text is safe to show, no retry.
                    logger.LogWarning("AI generation {RequestId} failed after {Seconds:F1} s: {Error}", requestId, seconds, error);
                    throw new AiGenerationException(string.IsNullOrWhiteSpace(error) ? UnavailableError : error);

                case HttpStatusCode.TooManyRequests:
                    // Still busy after the one retry, or Retry-After was too long to wait.
                    logger.LogWarning("AI service busy for {RequestId} (Retry-After: {RetryAfter})", requestId, response.Headers.RetryAfter);
                    throw new AiGenerationException(BusyError);

                default:
                    // 400 (our bug), 401 (wrong key), 500 and anything else: a config or code problem, not the user's.
                    logger.LogError("AI service answered {Status} for {RequestId}: {Error}", (int)response.StatusCode, requestId, Cut(body));
                    throw new AiGenerationException(UnavailableError);
            }
        }
    }

    private AiGenerationResult ReadResult(string body, string requestId, double seconds)
    {
        GenerateResponse? response;
        try
        {
            response = JsonSerializer.Deserialize<GenerateResponse>(body, Json);
        }
        catch (JsonException ex)
        {
            logger.LogError(ex, "AI response for {RequestId} is not in the contract's shape: {Body}", requestId, Cut(body));
            throw new AiGenerationException(InvalidResponseError, ex);
        }

        if (response is null)
        {
            logger.LogError("AI response for {RequestId} is empty", requestId);
            throw new AiGenerationException(InvalidResponseError);
        }

        var draft = new AiRoadmapDraft(response.Summary, response.Tags, response.Nodes);
        if (AiDraftValidator.Validate(draft) is { } problem)
        {
            logger.LogError("AI response for {RequestId} is invalid: {Problem}. Body: {Body}", requestId, problem, Cut(body));
            throw new AiGenerationException(InvalidResponseError);
        }

        logger.LogInformation(
            "AI generation {RequestId} took {Seconds:F1} s: {Nodes} nodes, model {Model}",
            requestId, seconds, draft.Nodes.Count, response.Model);

        return new AiGenerationResult(draft, response.Usage ?? new AiUsage(0, 0, 0), response.Model, response.Warnings ?? []);
    }

    private static string? ReadError(string body)
    {
        try
        {
            return JsonSerializer.Deserialize<ErrorResponse>(body, Json)?.Error;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Cut(string body) => body.Length <= MaxLoggedBodyLength ? body : body[..MaxLoggedBodyLength] + "...";

    private sealed record GenerateRequest(
        string Goal, KnowledgeLevel KnowledgeLevel, int HoursPerWeek, string Language, bool FreeResourcesOnly);

    private sealed record GenerateResponse(
        string Summary,
        IReadOnlyList<string> Tags,
        IReadOnlyList<AiDraftNode> Nodes,
        AiUsage? Usage = null,
        string? Model = null,
        IReadOnlyList<string>? Warnings = null);

    private sealed record ErrorResponse(string? Error = null);
}
