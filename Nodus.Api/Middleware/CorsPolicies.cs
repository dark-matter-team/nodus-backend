namespace Nodus.Api.Middleware;

public static class CorsPolicies
{
    public const string AllowedWebOrigins = "AllowedWebOrigins";

    public static bool AreSettingsValid(CorsSettings? settings)
    {
        if (settings is null)
            return false;

        var origins = settings.AllowedOrigins ?? [];
        var patterns = settings.AllowedOriginPatterns ?? [];

        if (origins.Length == 0 && patterns.Length == 0)
            return false;

        if (origins.Any(string.IsNullOrWhiteSpace))
            return false;

        return patterns.All(pattern => TryParsePattern(pattern, out _, out _, out _));
    }

    public static bool IsOriginAllowed(string? origin, CorsSettings? settings)
    {
        if (string.IsNullOrWhiteSpace(origin) || settings is null)
            return false;

        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri))
            return false;

        if (!string.Equals(uri.GetLeftPart(UriPartial.Authority), origin, StringComparison.OrdinalIgnoreCase))
            return false;

        foreach (var allowedOrigin in settings.AllowedOrigins ?? [])
        {
            if (string.Equals(origin, allowedOrigin, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        foreach (var pattern in settings.AllowedOriginPatterns ?? [])
        {
            if (!TryParsePattern(pattern, out var scheme, out var prefix, out var suffix))
                continue;

            if (!string.Equals(uri.Scheme, scheme, StringComparison.OrdinalIgnoreCase) || !uri.IsDefaultPort)
                continue;

            var host = uri.Host;
            if (!host.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                !host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var wildcardLength = host.Length - prefix.Length - suffix.Length;
            if (wildcardLength <= 0)
                continue;

            var wildcardPart = host.Substring(prefix.Length, wildcardLength);
            if (!wildcardPart.Contains('.'))
                return true;
        }

        return false;
    }

    public static bool TryParsePattern(string? pattern, out string scheme, out string prefix, out string suffix)
    {
        scheme = string.Empty;
        prefix = string.Empty;
        suffix = string.Empty;

        if (string.IsNullOrWhiteSpace(pattern))
            return false;

        var schemeSeparatorIndex = pattern.IndexOf("://", StringComparison.Ordinal);
        if (schemeSeparatorIndex <= 0)
            return false;

        var candidateScheme = pattern[..schemeSeparatorIndex];
        if (!string.Equals(candidateScheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(candidateScheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var hostPattern = pattern[(schemeSeparatorIndex + 3)..];
        if (string.IsNullOrWhiteSpace(hostPattern) ||
            hostPattern.IndexOfAny(['/', '?', '#', ':']) >= 0)
        {
            return false;
        }

        var firstWildcardIndex = hostPattern.IndexOf('*');
        if (firstWildcardIndex < 0 || firstWildcardIndex != hostPattern.LastIndexOf('*'))
            return false;

        scheme = candidateScheme;
        prefix = hostPattern[..firstWildcardIndex];
        suffix = hostPattern[(firstWildcardIndex + 1)..];
        return true;
    }
}