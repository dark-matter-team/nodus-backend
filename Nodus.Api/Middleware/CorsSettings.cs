namespace Nodus.Api.Middleware;

public class CorsSettings
{
    public const string SectionName = "Cors";

    public string[] AllowedOrigins { get; set; } = [];

    public string[] AllowedOriginPatterns { get; set; } = [];
}