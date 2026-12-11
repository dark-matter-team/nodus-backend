using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Net.Http.Headers;

namespace Nodus.Api.Middleware;

/// <summary>
/// Short server-side cache for the anonymous public catalog (KNU-120). A popular public tree is read from the
/// database about once a minute instead of on every visit. The default output cache rules still apply: only
/// GET/HEAD with 200, and never for a request with an Authorization header, so signed-in users always get fresh data.
/// Actions marked with <see cref="EvictsPublicCatalogAttribute"/> clear it at once; an owner's node edits in a public
/// tree show up on the site within <see cref="PublicCatalogDuration"/>. The cache is in memory, one per replica.
/// </summary>
public static class OutputCachePolicies
{
    public const string PublicCatalog = "public-catalog";

    public const string PublicCatalogTag = "public-catalog";

    public static readonly TimeSpan PublicCatalogDuration = TimeSpan.FromSeconds(60);

    public static IServiceCollection AddAppOutputCache(this IServiceCollection services) =>
        services.AddOutputCache(options =>
            options.AddPolicy(PublicCatalog, policy => policy
                .Expire(PublicCatalogDuration)
                .Tag(PublicCatalogTag)
                // The list differs by its filters and page.
                .SetVaryByQuery("search", "tag", "level", "page", "pageSize")
                // The CORS header is part of the stored response, so each web origin gets its own entry.
                .SetVaryByHeader(HeaderNames.Origin)));
}

/// <summary>
/// For actions that change what the public catalog shows (publish, clone, roadmap or account delete):
/// when the action succeeds, the cached catalog is dropped, so the change is visible at once.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class EvictsPublicCatalogAttribute : ActionFilterAttribute
{
    public override async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var executed = await next();
        if (executed.Exception is not null)
            return;

        var store = context.HttpContext.RequestServices.GetRequiredService<IOutputCacheStore>();
        await store.EvictByTagAsync(OutputCachePolicies.PublicCatalogTag, context.HttpContext.RequestAborted);
    }
}
