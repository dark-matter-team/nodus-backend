using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Nodus.Api.Extensions;

namespace Nodus.Api.Middleware;

public sealed class RateLimitSettings
{
    public const string SectionName = "RateLimits";

    public RateLimitPolicySettings Generate { get; set; } = new() { PermitLimit = 5, WindowMinutes = 10 };
    public RateLimitPolicySettings Login { get; set; } = new() { PermitLimit = 10, WindowMinutes = 5 };
    public RateLimitPolicySettings ForgotPassword { get; set; } = new() { PermitLimit = 3, WindowMinutes = 15 };
    public RateLimitPolicySettings VerifyResetCode { get; set; } = new() { PermitLimit = 10, WindowMinutes = 15 };
    public RateLimitPolicySettings ResetPassword { get; set; } = new() { PermitLimit = 10, WindowMinutes = 15 };
}

public sealed class RateLimitPolicySettings
{
    public int PermitLimit { get; set; } = 10;
    public int WindowMinutes { get; set; } = 15;
}

public static class RateLimitPolicies
{
    public const string Generate = "generate";
    public const string Login = "auth-login";
    public const string ForgotPassword = "auth-forgot-password";
    public const string VerifyResetCode = "auth-verify-reset-code";
    public const string ResetPassword = "auth-reset-password";

    public static IServiceCollection AddAppRateLimiters(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RateLimitSettings>()
            .Bind(configuration.GetSection(RateLimitSettings.SectionName))
            .Validate(s =>
                s.Generate is { PermitLimit: > 0, WindowMinutes: > 0 } &&
                s.Login is { PermitLimit: > 0, WindowMinutes: > 0 } &&
                s.ForgotPassword is { PermitLimit: > 0, WindowMinutes: > 0 } &&
                s.VerifyResetCode is { PermitLimit: > 0, WindowMinutes: > 0 } &&
                s.ResetPassword is { PermitLimit: > 0, WindowMinutes: > 0 },
                "All rate limit policies must have positive PermitLimit and WindowMinutes.")
            .ValidateOnStart();
        services.AddRateLimiter();

        services.AddOptions<RateLimiterOptions>()
            .Configure<IOptions<RateLimitSettings>>((options, rateLimitOptions) =>
            {
                var settings = rateLimitOptions.Value;

                options.AddPolicy(Generate, context => RateLimitPartition.GetFixedWindowLimiter(
                    context.User.Identity?.IsAuthenticated == true
                        ? context.User.GetUserId().ToString()
                        : GetClientIp(context),
                    _ => ToFixedWindowOptions(settings.Generate)));

                options.AddPolicy(Login, context => CreateIpPolicy(context, settings.Login));
                options.AddPolicy(ForgotPassword, context => CreateIpPolicy(context, settings.ForgotPassword));
                options.AddPolicy(VerifyResetCode, context => CreateIpPolicy(context, settings.VerifyResetCode));
                options.AddPolicy(ResetPassword, context => CreateIpPolicy(context, settings.ResetPassword));

                options.OnRejected = async (context, cancellationToken) =>
                {
                    context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;

                    if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                        context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();

                    var policyName = context.HttpContext.GetEndpoint()?.Metadata
                        .GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;

                    var errorMessage = policyName == Generate
                        ? "Too many roadmap generations. Please try again later."
                        : "Too many requests. Please try again later.";

                    await context.HttpContext.Response.WriteAsJsonAsync(
                        new { error = errorMessage }, cancellationToken);
                };
            });

        return services;
    }

    private static RateLimitPartition<string> CreateIpPolicy(HttpContext context, RateLimitPolicySettings policy) =>
        RateLimitPartition.GetFixedWindowLimiter(
            GetClientIp(context),
            _ => ToFixedWindowOptions(policy));

    private static string GetClientIp(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static FixedWindowRateLimiterOptions ToFixedWindowOptions(RateLimitPolicySettings policy) => new()
    {
        PermitLimit = policy.PermitLimit,
        Window = TimeSpan.FromMinutes(policy.WindowMinutes)
    };
}