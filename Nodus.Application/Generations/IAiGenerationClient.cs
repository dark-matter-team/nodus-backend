namespace Nodus.Application.Generations;

/// <summary>
/// Builds a roadmap draft for a goal: in the backend process today, the separate AI service after KNU-100.
/// </summary>
public interface IAiGenerationClient
{
    /// <exception cref="AiGenerationException">The draft could not be built; the message is safe to show.</exception>
    Task<AiGenerationResult> GenerateAsync(AiGenerationRequest request, CancellationToken cancellationToken);
}
