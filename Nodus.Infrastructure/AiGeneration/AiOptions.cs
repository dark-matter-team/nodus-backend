using System.ComponentModel.DataAnnotations;

namespace Nodus.Infrastructure.AiGeneration;

/// <summary>The separate AI service that builds roadmap drafts (section "Ai"). See ai-service-contract.md.</summary>
public sealed class AiOptions : IValidatableObject
{
    public const string SectionName = "Ai";

    /// <summary>The AI service's address, e.g. its internal Azure URL. Required.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>Shared key sent as X-Api-Key; the same value as the service's Service:ApiKey. Never in Git.</summary>
    public string? ApiKey { get; set; }

    /// <summary>The whole call, retries included. Above the service's own 180 s budget, below Azure's 240 s cut.</summary>
    [Range(1, 600)]
    public int TimeoutSeconds { get; set; } = 200;

    /// <summary>Calls to the service at the same time; the rest wait. The service answers 429 above its own limit.</summary>
    [Range(1, 20)]
    public int MaxConcurrentRequests { get; set; } = 2;

    /// <summary>A 429 is retried once only if its Retry-After is at most this long; otherwise the generation fails.</summary>
    [Range(0, 120)]
    public int MaxRetryAfterSeconds { get; set; } = 30;

    /// <summary>Wait before the one retry when the service did not answer at all (e.g. it is restarting).</summary>
    [Range(0, 60)]
    public int ConnectionRetryDelaySeconds { get; set; } = 3;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var url)
            || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
            yield return new ValidationResult("Ai:BaseUrl must be an http(s) URL.", [nameof(BaseUrl)]);

        if (string.IsNullOrWhiteSpace(ApiKey))
            yield return new ValidationResult("Ai:ApiKey is required.", [nameof(ApiKey)]);
    }
}
