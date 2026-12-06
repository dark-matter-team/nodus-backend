using Google.Apis.Auth;
using Microsoft.Extensions.Options;
using Nodus.Application.Auth;
using Nodus.Application.Exceptions;

namespace Nodus.Infrastructure.Auth;

public class GoogleTokenValidator(IOptions<GoogleSettings> googleOptions) : IGoogleTokenValidator
{
    private readonly GoogleSettings _google = googleOptions.Value;

    public async Task<GoogleUserPayload> ValidateAsync(string idToken, CancellationToken cancellationToken = default)
    {
        var allowedAudiences = _google.GetAllClientIds();
        if (allowedAudiences.Count == 0)
            throw new InvalidOperationException("Google OAuth client IDs are not configured.");

        var settings = new GoogleJsonWebSignature.ValidationSettings
        {
            Audience = allowedAudiences
        };

        GoogleJsonWebSignature.Payload payload;
        try
        {
            payload = await GoogleJsonWebSignature.ValidateAsync(idToken, settings);
        }
        catch (Exception ex) when (ex is InvalidJwtException
                                      or FormatException
                                      or ArgumentException
                                      or Newtonsoft.Json.JsonException)
        {
            throw new UnauthorizedException("Invalid Google token");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new ServiceUnavailableException("Google authentication is unavailable", ex);
        }

        if (!payload.EmailVerified || string.IsNullOrEmpty(payload.Email))
            throw new UnauthorizedException("Google account email is missing or not verified");

        return new GoogleUserPayload(payload.Subject, payload.Email, payload.Name, payload.Picture);
    }
}