using Microsoft.AspNetCore.Http;

namespace DotBlaze.Tests;

/// <summary>Lets the request through when the "role" header is one of the parameters.</summary>
public sealed class EnsureRole : IParameterizedRouteMiddleware
{
    public static readonly List<string[]> Seen = [];

    public Task Handle(HttpContext context, Func<Task> next, string[] parameters)
    {
        Seen.Add(parameters);
        if (parameters.Contains(context.Request.Headers["role"].ToString())) return next();
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }
}

public sealed class AddTagHeader : IRouteMiddleware
{
    public async Task Handle(HttpContext context, Func<Task> next)
    {
        context.Response.Headers.Append("x-tag", "1");
        await next();
    }
}

[Collection("database")]
public class RouteMiddlewareTest
{
    static RouteRegistry Registry()
    {
        var registry = new RouteRegistry();
        registry.Aliases["role"] = typeof(EnsureRole);
        registry.Aliases["tag"] = typeof(AddTagHeader);
        return registry;
    }

    static async Task<(int Status, bool Reached)> Run(RouteMiddlewareEntry[] middleware, string role)
    {
        var http = new DefaultHttpContext { RequestServices = ServiceScope.Current };
        http.Request.Headers["role"] = role;
        http.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(new RouteMiddlewareMetadata(middleware)), "test"));
        var reached = false;
        await RouteMiddlewarePipeline.Run(http, () => { reached = true; return Task.CompletedTask; });
        return (http.Response.StatusCode, reached);
    }

    [Fact]
    public void Parameters_after_the_colon_are_split_on_commas()
    {
        var entries = Registry().ResolveMiddleware(["tag", "role:admin, editor", "role"], "/x");

        Assert.Equal([typeof(AddTagHeader), typeof(EnsureRole), typeof(EnsureRole)], entries.Select(e => e.Type));
        Assert.Empty(entries[0].Parameters);
        Assert.Equal(["admin", "editor"], entries[1].Parameters);
        Assert.Empty(entries[2].Parameters);
    }

    [Fact]
    public void Unknown_aliases_and_parameters_for_plain_middleware_fail_at_startup()
    {
        var registry = Registry();
        var unknown = Assert.Throws<InvalidOperationException>(() => registry.ResolveMiddleware(["rol:admin"], "/x"));
        Assert.Contains("Unknown route middleware: rol", unknown.Message);

        var plain = Assert.Throws<InvalidOperationException>(() => registry.ResolveMiddleware(["tag:1"], "/x"));
        Assert.Contains("does not take parameters", plain.Message);
    }

    [Fact]
    public async Task Parameters_reach_the_middleware()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var middleware = Registry().ResolveMiddleware(["tag", "role:admin,editor"], "/x");

            var editor = await Run(middleware, "editor");
            Assert.True(editor.Reached);
            Assert.Equal(200, editor.Status);

            var guest = await Run(middleware, "guest");
            Assert.False(guest.Reached);
            Assert.Equal(403, guest.Status);

            Assert.Equal(["admin", "editor"], EnsureRole.Seen[^1]);

            // Without parameters the middleware gets an empty array; also callable as a plain IRouteMiddleware.
            var none = Registry().ResolveMiddleware(["role"], "/x");
            Assert.False((await Run(none, "admin")).Reached);
            Assert.Empty(EnsureRole.Seen[^1]);
        });
    }
}
