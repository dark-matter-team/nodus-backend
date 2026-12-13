using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Nodus.Application.Auth;
using Nodus.Application.Catalog;
using Nodus.Application.Generations;
using Nodus.Application.Nodes;
using Nodus.Application.Roadmaps;
using Nodus.Infrastructure.AiGeneration;
using Nodus.Infrastructure.Auth;
using Nodus.Infrastructure.Generations;

namespace Nodus.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // AI generation: the separate AI service (KNU-100). The backend has no AI code or model keys of its own (KNU-123).
        services.AddOptions<AiOptions>()
            .Bind(configuration.GetSection(AiOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddRemoteAiGeneration();

        // The background generation queue (KNU-89).
        services.AddOptions<GenerationOptions>()
            .Bind(configuration.GetSection(GenerationOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<GenerationQueueSignal>();
        services.AddScoped<GenerationProcessor>();
        services.AddHostedService<GenerationWorker>();
        services.AddScoped<IGenerationLimiter, GenerationLimiter>();

        // Auth (KNU-99).   
        services.Configure<JwtSettings>(configuration.GetSection(JwtSettings.SectionName));
        services.Configure<GoogleSettings>(configuration.GetSection(GoogleSettings.SectionName));
        services.AddOptions<AuthSecuritySettings>()
            .Bind(configuration.GetSection(AuthSecuritySettings.SectionName))
            .Validate(s => s.MaxPasswordResetFailedAttempts > 0, "MaxPasswordResetFailedAttempts must be greater than 0.")
            .ValidateOnStart();
        services.AddSingleton<IJwtTokenGenerator, JwtTokenGenerator>();
        services.AddSingleton<IGoogleTokenValidator, GoogleTokenValidator>();
        services.AddSingleton<IPasswordHasher, BcryptPasswordHasher>();
        services.AddScoped<AuthService>();

        // Catalog (KNU-99).
        services.AddScoped<CatalogService>();

        // Nodes (KNU-109).
        services.AddScoped<NodeService>();

        // Roadmaps (KNU-109).
        services.AddScoped<RoadmapService>();

        return services;
    }
}
