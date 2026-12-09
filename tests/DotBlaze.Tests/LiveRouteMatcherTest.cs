using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

public class LiveRouteMatcherTest
{
    static RouteEndpoint Endpoint(string pattern, string method = "GET", int order = 0, string? name = null)
    {
        var metadata = new List<object> { new HttpMethodMetadata([method]) };
        if (name is not null) metadata.Add(new RouteNameIs(name));
        return new RouteEndpoint(_ => Task.CompletedTask, RoutePatternFactory.Parse(pattern), order, new EndpointMetadataCollection(metadata), pattern);
    }

    static (LiveRouteMatcher Matcher, HttpContext Http) Matcher(params Endpoint[] endpoints)
    {
        var services = new ServiceCollection().AddRouting().BuildServiceProvider();
        return (new LiveRouteMatcher(new DefaultEndpointDataSource(endpoints), services.GetRequiredService<ParameterPolicyFactory>()),
            new DefaultHttpContext { RequestServices = services });
    }

    [Fact]
    public void Literal_segments_win_over_parameters_whatever_the_registration_order()
    {
        var (matcher, http) = Matcher(Endpoint("posts/{post}", name: "posts.show"), Endpoint("posts/create", name: "posts.create"));
        Assert.Equal("posts.create|/posts/create", LiveRouteMatcher.Identity(matcher.Match(http, "/posts/create", "GET")!.Value.Endpoint));
        var show = matcher.Match(http, "/posts/7", "GET")!.Value;
        Assert.Equal("posts.show|/posts/{post}", LiveRouteMatcher.Identity(show.Endpoint));
        Assert.Equal("7", show.Values["post"]);
    }

    [Fact]
    public void Constraints_methods_and_order_are_respected()
    {
        var (matcher, http) = Matcher(Endpoint("items/{id:int}", name: "items.show"), Endpoint("items/{slug}", order: 1, name: "items.slug"),
            Endpoint("forms", "POST", name: "forms.store"));
        Assert.Equal("items.show|/items/{id:int}", LiveRouteMatcher.Identity(matcher.Match(http, "/items/5", "GET")!.Value.Endpoint));
        Assert.Equal("items.slug|/items/{slug}", LiveRouteMatcher.Identity(matcher.Match(http, "/items/five", "GET")!.Value.Endpoint));
        Assert.Null(matcher.Match(http, "/forms", "GET"));
        Assert.NotNull(matcher.Match(http, "/forms", "POST"));
        Assert.Null(matcher.Match(http, "/missing", "GET"));
    }

    [Fact]
    public void Unnamed_routes_are_identified_by_their_pattern() =>
        Assert.Equal("|/about", LiveRouteMatcher.Identity(Endpoint("/about")));
}
