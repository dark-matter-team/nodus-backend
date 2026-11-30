using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Nodus.Agent;
using Nodus.Application.Generation;
using Nodus.Infrastructure.AiGeneration;

namespace Nodus.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // In-process AI generation until the backend calls the AI service (KNU-100).
        services.AddRoadmapAgent(configuration);
        services.AddSingleton<IAiGenerationClient, InProcessAiGenerationClient>();

        return services;
    }
}
