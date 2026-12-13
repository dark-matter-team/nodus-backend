namespace Nodus.Application.Generations;

/// <summary>
/// Builds a roadmap draft for a goal in the separate AI service (config section <c>Ai</c>).
/// </summary>
public interface IAiGenerationClient
{
    /// <exception cref="AiGenerationException">The draft could not be built; the message is safe to show.</exception>
    Task<AiGenerationResult> GenerateAsync(AiGenerationRequest request, CancellationToken cancellationToken);
}
