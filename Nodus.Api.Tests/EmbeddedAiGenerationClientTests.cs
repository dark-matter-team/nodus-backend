using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Nodus.Agent.Pipeline;
using Nodus.Application.Generations;
using Nodus.Domain.Enums;
using Nodus.Infrastructure;

namespace Nodus.Api.Tests;

/// <summary>The generator embedded in the backend (Nodus.Agent, Fake provider) behind IAiGenerationClient.</summary>
public class EmbeddedAiGenerationClientTests
{
    private static readonly AiGenerationRequest Request = new("Data Engineer", KnowledgeLevel.Beginner, 5, "en", true);

    [Fact]
    public async Task Returns_the_draft_in_the_contract_shape()
    {
        var client = CreateClient();

        var result = await client.GenerateAsync(Request, CancellationToken.None);

        var nodes = result.Draft.Nodes.ToDictionary(n => n.Id);
        Assert.Equal(6, nodes.Count);
        Assert.Equal(["git"], nodes["python-basics"].Prerequisites);
        Assert.Equal(AiNodeCategory.Practice, nodes["core-skill"].Category);
        Assert.Equal(AiNodeCategory.Project, nodes["pet-project"].Category);
        Assert.Equal(AiNodeStatus.Todo, nodes["git"].Status);
        Assert.Equal(3, nodes["git"].Steps.Count);
        Assert.Equal("https://git-scm.com/book/en/v2", Assert.Single(nodes["git"].Resources).Url);
        Assert.Contains("5 h/week", result.Draft.Summary);
        Assert.Equal(["demo", "programming"], result.Draft.Tags);

        // The draft maps to a tree, as in the synchronous generate endpoint.
        var roadmap = AiRoadmapMapper.ToEntity(result.Draft, Guid.NewGuid(), Request.Goal, Request.KnowledgeLevel, 5);
        Assert.Single(roadmap.Nodes, n => n.ParentNodeId is null);
    }

    [Fact]
    public async Task Generator_error_becomes_a_user_facing_error()
    {
        var client = CreateClient(new ThrowingBuilder(new RoadmapGenerationException("The model refused.")));

        var e = await Assert.ThrowsAsync<AiGenerationException>(() => client.GenerateAsync(Request, CancellationToken.None));

        Assert.Equal("Could not generate the roadmap: The model refused.", e.Message);
    }

    [Fact]
    public async Task Provider_error_is_hidden_behind_a_generic_message()
    {
        var client = CreateClient(new ThrowingBuilder(new HttpRequestException("Connection refused (10.0.0.5)")));

        var e = await Assert.ThrowsAsync<AiGenerationException>(() => client.GenerateAsync(Request, CancellationToken.None));

        Assert.DoesNotContain("10.0.0.5", e.Message);
        Assert.IsType<HttpRequestException>(e.InnerException);
    }

    [Fact]
    public async Task Caller_cancellation_is_not_turned_into_an_ai_error()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CreateClient().GenerateAsync(Request, cts.Token));
    }

    private static IAiGenerationClient CreateClient(IRoadmapBuilder? builder = null)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Agent:Provider"] = "Fake",
                ["Agent:CheckLinks"] = "false",
            })
            .Build();

        var services = new ServiceCollection().AddLogging().AddInfrastructure(config);
        if (builder is not null)
        {
            services.AddSingleton(builder);
        }

        return services.BuildServiceProvider().GetRequiredService<IAiGenerationClient>();
    }

    private sealed class ThrowingBuilder(Exception error) : IRoadmapBuilder
    {
        public Task<BuildResult> BuildAsync(BuildRequest request, CancellationToken ct) => throw error;
    }
}
