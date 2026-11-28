using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

[Collection("database")]
public class RouteIsTest
{
    static DefaultHttpContext Matched(string? name)
    {
        var http = new DefaultHttpContext();
        var metadata = name is null ? new EndpointMetadataCollection() : new EndpointMetadataCollection(new RouteNameIs(name));
        http.SetEndpoint(new Endpoint(null, metadata, "test"));
        return http;
    }

    [Theory]
    [InlineData("dashboard", "dashboard", true)]
    [InlineData("dashboard", "dashboard.show", false)]
    [InlineData("admin.*", "admin.users", true)]
    [InlineData("admin.*", "admin.users.edit", true)]
    [InlineData("admin.*", "admin", false)]
    [InlineData("admin.*", "administrator.users", false)]
    [InlineData("*.edit", "posts.edit", true)]
    [InlineData("*.edit", "posts.editor", false)]
    [InlineData("posts.*.edit", "posts.comments.edit", true)]
    [InlineData("posts.*.edit", "posts.edit", false)]
    [InlineData("a*a", "a", false)]
    [InlineData("a*a", "aa", true)]
    [InlineData("*", "anything", true)]
    [InlineData("Dashboard", "dashboard", false)]
    public void Patterns_match_like_Laravel(string pattern, string name, bool expected) =>
        Assert.Equal(expected, RouteNames.Matches(pattern, name));

    [Fact]
    public void Request_RouteIs_checks_any_of_the_patterns()
    {
        var request = Matched("posts.edit").Request;

        Assert.Equal("posts.edit", request.RouteName());
        Assert.True(request.RouteIs("posts.*"));
        Assert.True(request.RouteIs("comments.*", "posts.edit"));
        Assert.False(request.RouteIs("comments.*", "posts.index"));
        Assert.False(request.RouteIs());
    }

    [Fact]
    public void Unnamed_or_unmatched_routes_match_nothing()
    {
        Assert.Null(Matched(null).Request.RouteName());
        Assert.False(Matched(null).Request.RouteIs("*"));
        Assert.False(new DefaultHttpContext().Request.RouteIs("*"));
    }

    [Fact]
    public async Task Route_facade_reads_the_current_request()
    {
        var app = await TestApp.Create();
        await app.Run(() =>
        {
            var accessor = ServiceScope.Current.GetRequiredService<IHttpContextAccessor>();
            accessor.HttpContext = null;
            Assert.Null(Route.CurrentRouteName());
            Assert.False(Route.Is("*"));

            accessor.HttpContext = Matched("admin.users.index");
            Assert.Equal("admin.users.index", Route.CurrentRouteName());
            Assert.True(Route.Is("admin.*"));
            Assert.False(Route.Is("posts.*"));
            accessor.HttpContext = null;
            return Task.CompletedTask;
        });
    }
}
