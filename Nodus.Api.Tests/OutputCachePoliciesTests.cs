using System.Net.Http.Headers;
using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Nodus.Api.Controllers;
using Nodus.Api.Middleware;

namespace Nodus.Api.Tests;

/// <summary>
/// The public catalog cache (KNU-120) on a small test server: the endpoint counts how often it really runs.
/// </summary>
public class OutputCachePoliciesTests : IAsyncLifetime
{
    private const string Url = "/api/public-roadmaps";

    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private int _calls;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddAppOutputCache();

        _app = builder.Build();
        _app.UseOutputCache();
        _app.MapGet(Url, () => Results.Ok(Interlocked.Increment(ref _calls)))
            .CacheOutput(OutputCachePolicies.PublicCatalog);

        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    [Fact]
    public async Task SameRequestTwice_SecondIsServedFromCache()
    {
        var first = await _client.GetStringAsync(Url);
        var second = await _client.GetStringAsync(Url);

        Assert.Equal(1, _calls);
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task DifferentPage_IsNotServedFromCache()
    {
        await _client.GetStringAsync($"{Url}?page=1");
        await _client.GetStringAsync($"{Url}?page=2");

        Assert.Equal(2, _calls);
    }

    [Fact]
    public async Task DifferentSearch_IsNotServedFromCache()
    {
        await _client.GetStringAsync($"{Url}?search=kotlin");
        await _client.GetStringAsync($"{Url}?search=dotnet");

        Assert.Equal(2, _calls);
    }

    [Fact]
    public async Task DifferentOrigin_GetsItsOwnEntry()
    {
        await SendAsync(r => r.Headers.Add("Origin", "https://nodus-web-lyart.vercel.app"));
        await SendAsync(r => r.Headers.Add("Origin", "http://localhost:3000"));

        Assert.Equal(2, _calls);
    }

    [Fact]
    public async Task RequestWithAuthorization_IsNeverCached()
    {
        await SendAsync(r => r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "token"));
        await SendAsync(r => r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "token"));

        Assert.Equal(2, _calls);
    }

    [Fact]
    public async Task EvictByCatalogTag_NextRequestIsFresh()
    {
        await _client.GetStringAsync(Url);
        var store = _app.Services.GetRequiredService<IOutputCacheStore>();
        await store.EvictByTagAsync(OutputCachePolicies.PublicCatalogTag, CancellationToken.None);
        await _client.GetStringAsync(Url);

        Assert.Equal(2, _calls);
    }

    [Theory]
    [InlineData(nameof(CatalogController.GetPublicRoadmaps))]
    [InlineData(nameof(CatalogController.GetPublicRoadmapById))]
    public void PublicCatalogReads_UseThePublicCatalogPolicy(string action)
    {
        var attribute = typeof(CatalogController).GetMethod(action)!.GetCustomAttribute<OutputCacheAttribute>();

        Assert.Equal(OutputCachePolicies.PublicCatalog, attribute?.PolicyName);
    }

    [Theory]
    [InlineData(typeof(CatalogController), nameof(CatalogController.PublishRoadmap))]
    [InlineData(typeof(CatalogController), nameof(CatalogController.CloneRoadmap))]
    [InlineData(typeof(RoadmapsController), nameof(RoadmapsController.DeleteRoadmap))]
    [InlineData(typeof(AuthController), nameof(AuthController.DeleteAccount))]
    public void ActionsThatChangeTheCatalog_EvictIt(Type controller, string action)
    {
        var method = controller.GetMethod(action)!;

        Assert.NotNull(method.GetCustomAttribute<EvictsPublicCatalogAttribute>());
        Assert.Null(method.GetCustomAttribute<OutputCacheAttribute>());
    }

    [Fact]
    public async Task EvictsPublicCatalog_SuccessfulAction_DropsTheCache()
    {
        await _client.GetStringAsync(Url);
        await RunEvictingActionAsync(exception: null);
        await _client.GetStringAsync(Url);

        Assert.Equal(2, _calls);
    }

    [Fact]
    public async Task EvictsPublicCatalog_FailedAction_KeepsTheCache()
    {
        await _client.GetStringAsync(Url);
        await RunEvictingActionAsync(new InvalidOperationException("not found"));
        await _client.GetStringAsync(Url);

        Assert.Equal(1, _calls);
    }

    /// <summary>Runs the filter around a fake action that ends with <paramref name="exception"/> or succeeds.</summary>
    private async Task RunEvictingActionAsync(Exception? exception)
    {
        var httpContext = new DefaultHttpContext { RequestServices = _app.Services };
        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        var filters = new List<IFilterMetadata>();
        var executing = new ActionExecutingContext(actionContext, filters, new Dictionary<string, object?>(), new object());

        await new EvictsPublicCatalogAttribute().OnActionExecutionAsync(executing,
            () => Task.FromResult(new ActionExecutedContext(actionContext, filters, new object()) { Exception = exception }));
    }

    private async Task SendAsync(Action<HttpRequestMessage> configure)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Url);
        configure(request);
        using var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();
    }
}
