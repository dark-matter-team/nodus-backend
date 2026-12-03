using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Nodus.Agent;
using Nodus.Application.Generations;
using Nodus.Infrastructure.AiGeneration;
using Nodus.Infrastructure.Generations;

namespace Nodus.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // AI generation embedded in the backend until the backend calls the AI service (KNU-100).
        services.AddRoadmapAgent(configuration);
        services.AddSingleton<IAiGenerationClient, EmbeddedAiGenerationClient>();

        // The background generation queue (KNU-89).
        services.AddOptions<GenerationOptions>()
            .Bind(configuration.GetSection(GenerationOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<GenerationCancellation>();
        services.AddSingleton<GenerationQueueSignal>();
        services.AddScoped<GenerationProcessor>();
        services.AddHostedService<GenerationWorker>();

        return services;
    }
}
