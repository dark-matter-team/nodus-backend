namespace Nodus.Application.Generations;

/// <summary>The AI could not build a roadmap. The message is safe to show to the user; details are logged.</summary>
public sealed class AiGenerationException(string message, Exception? innerException = null)
    : Exception(message, innerException);
