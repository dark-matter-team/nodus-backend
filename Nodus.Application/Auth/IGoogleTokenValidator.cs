namespace Nodus.Application.Auth;

public record GoogleUserPayload(string Subject, string Email, string? Name, string? Picture);

public interface IGoogleTokenValidator
{
    Task<GoogleUserPayload> ValidateAsync(string idToken, CancellationToken cancellationToken = default);
}