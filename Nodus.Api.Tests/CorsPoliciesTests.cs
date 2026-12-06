using Nodus.Api.Middleware;

namespace Nodus.Api.Tests;

public class CorsPoliciesTests
{
    private static readonly CorsSettings DefaultSettings = new()
    {
        AllowedOrigins =
        [
            "https://nodus-web-lyart.vercel.app",
            "http://localhost:3000"
        ],
        AllowedOriginPatterns =
        [
            "https://nodus-web-*-nodus19.vercel.app"
        ]
    };

    [Theory]
    [InlineData("https://nodus-web-lyart.vercel.app")]
    [InlineData("HTTPS://NODUS-WEB-LYART.VERCEL.APP")]
    [InlineData("http://localhost:3000")]
    [InlineData("https://nodus-web-abc123-nodus19.vercel.app")]
    [InlineData("https://nodus-web-git-feature-test-nodus19.vercel.app")]
    public void IsOriginAllowed_AllowedOrigins_ReturnsTrue(string origin)
    {
        Assert.True(CorsPolicies.IsOriginAllowed(origin, DefaultSettings));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-uri")]
    [InlineData("https://nodus-web-lyart.vercel.app/")]
    [InlineData("https://nodus-web-lyart.vercel.app/api")]
    [InlineData("http://nodus-web-lyart.vercel.app")]
    [InlineData("https://localhost:3000")]
    [InlineData("http://localhost:3001")]
    [InlineData("http://nodus-web-abc123-nodus19.vercel.app")]
    [InlineData("https://nodus-web-abc123-nodus19.vercel.app:8443")]
    [InlineData("https://nodus-web--nodus19.vercel.app")]
    [InlineData("https://nodus-web-evil.sub-nodus19.vercel.app")]
    [InlineData("https://nodus-web-abc123-otherteam.vercel.app")]
    [InlineData("https://other-web-abc123-nodus19.vercel.app")]
    [InlineData("https://evil.com")]
    public void IsOriginAllowed_DisallowedOrigins_ReturnsFalse(string? origin)
    {
        Assert.False(CorsPolicies.IsOriginAllowed(origin, DefaultSettings));
    }

    [Fact]
    public void IsOriginAllowed_NullSettings_ReturnsFalse()
    {
        Assert.False(CorsPolicies.IsOriginAllowed("https://nodus-web-lyart.vercel.app", null));
    }

    [Fact]
    public void AreSettingsValid_DefaultSettings_ReturnsTrue()
    {
        Assert.True(CorsPolicies.AreSettingsValid(DefaultSettings));
    }

    [Fact]
    public void AreSettingsValid_EmptySettings_ReturnsFalse()
    {
        var empty = new CorsSettings();
        Assert.False(CorsPolicies.AreSettingsValid(empty));
    }

    [Theory]
    [InlineData("")]
    [InlineData("nodus-web-*-nodus19.vercel.app")]
    [InlineData("ftp://nodus-web-*-nodus19.vercel.app")]
    [InlineData("https://nodus-web-nodus19.vercel.app")]
    [InlineData("https://nodus-web-*-*-nodus19.vercel.app")]
    [InlineData("https://nodus-web-*-nodus19.vercel.app/path")]
    [InlineData("https://nodus-web-*-nodus19.vercel.app:8443")]
    public void AreSettingsValid_InvalidPattern_ReturnsFalse(string pattern)
    {
        var settings = new CorsSettings
        {
            AllowedOriginPatterns = [pattern]
        };

        Assert.False(CorsPolicies.AreSettingsValid(settings));
    }
}