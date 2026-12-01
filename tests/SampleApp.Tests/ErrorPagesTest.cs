using DotBlaze.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;

namespace SampleApp.Tests;

[Collection("app")]
public class ErrorPagesTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Theory]
    [InlineData(true, "text/html", true)]
    [InlineData(true, "text/plain", false)]
    [InlineData(true, "application/json", false)]
    [InlineData(false, "text/html", false)]
    public async Task Unhandled_browser_exceptions_use_the_debug_page(bool debug, string accept, bool detailedHtml)
    {
        using var host = app.WithWebHostBuilder(builder => builder.UseSetting("app:debug", debug.ToString()));
        var response = await host.Server.SendAsync(context =>
        {
            context.Request.Method = "GET";
            context.Request.Path = "/orders/42";
            context.Request.Headers.Accept = accept;
            context.Request.Headers.Authorization = "Bearer private-header-value";
            context.Request.QueryString = new QueryString("?token=private-query-value");
            context.SetEndpoint(new RouteEndpoint(_ => throw new InvalidOperationException("Missing <order>"),
                RoutePatternFactory.Parse("/orders/{id}"), 0, EndpointMetadataCollection.Empty, "Order details"));
        });
        Assert.Equal(500, response.Response.StatusCode);
        var body = await new StreamReader(response.Response.Body).ReadToEndAsync();
        Assert.Equal(detailedHtml, body.Contains("Copy as Markdown"));
        if (detailedHtml)
        {
            Assert.Contains("Missing &lt;order&gt;", body);
            Assert.Contains("ErrorPagesTest.cs", body);
            Assert.Contains("/orders/{id}", body);
            Assert.Contains("[redacted]", body);
            Assert.DoesNotContain("private-header-value", body);
            Assert.DoesNotContain("private-query-value", body);
        }
        if (!debug) Assert.DoesNotContain("InvalidOperationException", body);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Unknown_pages_use_the_debug_page_or_the_404_view(bool debug)
    {
        using var host = app.WithWebHostBuilder(builder => builder.UseSetting("app:debug", debug.ToString()));
        using var browser = host.CreateClient();
        browser.DefaultRequestHeaders.Accept.ParseAdd("text/html");
        using var response = await browser.GetAsync("/no-such-page");
        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        if (debug)
        {
            Assert.Contains("<strong>404</strong> Not Found", body);
            Assert.Contains("Copy as Markdown", body);
            Assert.Contains("No stack frames were recorded.", body);
            Assert.DoesNotContain("<nav", body);
        }
        else
        {
            Assert.Contains("Page not found", body);
            Assert.Contains("<nav", body);
            Assert.DoesNotContain("Copy as Markdown", body);
        }
    }

    [Fact]
    public async Task Abort_uses_the_debug_page_with_the_original_status_and_stack_trace()
    {
        var response = await app.Server.SendAsync(context =>
        {
            context.Request.Method = "GET";
            context.Request.Path = "/restricted";
            context.Request.Headers.Accept = "text/html";
            context.SetEndpoint(new RouteEndpoint(_ => throw new DotBlaze.HttpException(403, "Members only."),
                RoutePatternFactory.Parse("/restricted"), 0, EndpointMetadataCollection.Empty, "Restricted"));
        });

        Assert.Equal(403, response.Response.StatusCode);
        var body = await new StreamReader(response.Response.Body).ReadToEndAsync();
        Assert.Contains("<strong>403</strong> Forbidden", body);
        Assert.Contains("Members only.", body);
        Assert.Contains("Copy as Markdown", body);
        Assert.Contains("ErrorPagesTest.cs", body);
    }

    [Fact]
    public async Task Missing_models_answer_404_json_for_api_requests()
    {
        (await app.Client().GetJson("/api/posts/987654"))
            .AssertNotFound()
            .AssertJson(new { message = "Not Found" });
    }
}
