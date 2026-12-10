using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Nodus.Application.Generations;
using Polly;

namespace Nodus.Infrastructure.AiGeneration;

/// <summary>
/// The HTTP client of the AI service with the retries of ai-service-contract.md:
/// one retry when there is no response, one retry on a 429 with a short Retry-After,
/// nothing else (a 503 was already retried by the service; a timeout or a cancel is never retried).
/// </summary>
public static class RemoteAiGenerationSetup
{
    public const string PipelineName = "ai-service";

    /// <summary>Calls that may wait for a free slot; beyond this they fail at once as "busy".</summary>
    private const int MaxQueuedCalls = 100;

    public static IServiceCollection AddRemoteAiGeneration(this IServiceCollection services)
    {
        services.AddHttpClient<IAiGenerationClient, RemoteAiGenerationClient>((sp, http) =>
            {
                var options = sp.GetRequiredService<IOptions<AiOptions>>().Value;
                http.BaseAddress = new Uri(options.BaseUrl!.TrimEnd('/') + "/");
                // One limit for the whole call, retries included.
                http.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
                http.DefaultRequestHeaders.Add(RemoteAiGenerationClient.ApiKeyHeader, options.ApiKey);
            })
            .AddResilienceHandler(PipelineName, (pipeline, context) =>
            {
                var options = context.ServiceProvider.GetRequiredService<IOptions<AiOptions>>().Value;

                // Outside the retry: a retried call keeps its slot. The pipeline is shared by all calls of this backend instance.
                pipeline.AddConcurrencyLimiter(options.MaxConcurrentRequests, MaxQueuedCalls);

                pipeline.AddRetry(new HttpRetryStrategyOptions
                {
                    MaxRetryAttempts = 1,
                    ShouldRetryAfterHeader = false,
                    ShouldHandle = args => ValueTask.FromResult(RetryDelay(args.Outcome, options) is not null),
                    DelayGenerator = args => ValueTask.FromResult(RetryDelay(args.Outcome, options)),
                });
            });

        return services;
    }

    /// <summary>How long to wait before the one retry, or null when this outcome is not retried.</summary>
    public static TimeSpan? RetryDelay(Outcome<HttpResponseMessage> outcome, AiOptions options)
    {
        // No response at all. A cancel or a timeout is an OperationCanceledException and is not retried.
        if (outcome.Exception is HttpRequestException)
            return TimeSpan.FromSeconds(options.ConnectionRetryDelaySeconds);

        if (outcome.Result is { StatusCode: HttpStatusCode.TooManyRequests } response
            && RetryAfter(response) is { } wait
            && wait <= TimeSpan.FromSeconds(options.MaxRetryAfterSeconds))
            return wait;

        return null;
    }

    private static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        if (header?.Delta is { } delta)
            return delta < TimeSpan.Zero ? TimeSpan.Zero : delta;
        if (header?.Date is { } date)
        {
            var wait = date - DateTimeOffset.UtcNow;
            return wait < TimeSpan.Zero ? TimeSpan.Zero : wait;
        }

        // A 429 without Retry-After: we do not know how long to wait, so it is not retried.
        return null;
    }
}
