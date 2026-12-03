using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Nodus.Agent;
using Nodus.Application.Generations;
using Nodus.Infrastructure.AiGeneration;

namespace Nodus.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // AI generation embedded in the backend until the backend calls the AI service (KNU-100).
        services.AddRoadmapAgent(configuration);
        services.AddSingleton<IAiGenerationClient, EmbeddedAiGenerationClient>();

        return services;
    }
}
