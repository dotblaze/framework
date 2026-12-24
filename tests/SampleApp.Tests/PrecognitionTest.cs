using DotBlaze;
using DotBlaze.Testing;
using SampleApp.Models;

namespace SampleApp.Tests;

[Collection("app")]
public class PrecognitionTest(BlogApp app) : IClassFixture<BlogApp>
{
    TestClient Client(string? only = null)
    {
        var client = app.Client().WithHeader("Precognition", "true");
        return only is null ? client : client.WithHeader("Precognition-Validate-Only", only);
    }

    static string? Header(TestResponse response, string name) =>
        response.Response.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;

    [Fact]
    public async Task Valid_input_answers_204_without_running_the_action()
    {
        var response = await Client().PostJson("/_testing/precognition", new { name = "Ada", age = 36, items = new[] { new { title = "One" } } });
        response.AssertStatus(204);
        Assert.Equal(("true", "true"), (Header(response, "Precognition"), Header(response, "Precognition-Success")));
        Assert.Contains("Precognition", Header(response, "Vary"));

        // The same request without the header runs it.
        var real = (await app.Client().PostJson("/_testing/precognition", new { name = "Ada", age = 36 })).AssertOk();
        Assert.Equal("Ada is 36", (string)real.Json()!["done"]!);
        Assert.Null(Header(real, "Precognition"));
        Assert.Contains("Precognition", Header(real, "Vary"));
    }

    [Fact]
    public async Task Errors_use_the_clients_names_and_only_the_fields_it_asks_about()
    {
        var input = new { name = "", age = 5, items = new[] { new { title = "One" }, new { title = "" } } };
        var all = (await Client().PostJson("/_testing/precognition", input)).AssertStatus(422);
        Assert.Equal("true", Header(all, "Precognition"));
        Assert.Equal(["age", "items.1.title", "name"], all.Json()!["errors"]!.AsObject().Select(e => e.Key).Order());

        var one = (await Client("age").PostJson("/_testing/precognition", input)).AssertStatus(422);
        Assert.Equal(["age"], one.Json()!["errors"]!.AsObject().Select(e => e.Key));
        (await Client("items.*.title").PostJson("/_testing/precognition", input)).AssertStatus(422);
        (await Client("items.0.title").PostJson("/_testing/precognition", input)).AssertStatus(204);
        // A field without the header's name is not reported, but the real request still fails.
        (await app.Client().WithHeader("Precognition-Validate-Only", "items.0.title").PostJson("/_testing/precognition", input)).AssertStatus(422);
    }

    [Fact]
    public async Task A_value_of_the_wrong_type_is_an_error_for_its_field_only()
    {
        var input = new { name = "Ada", age = "", note = 5 };
        var response = (await Client().PostJson("/_testing/precognition", input)).AssertStatus(422);
        Assert.Equal(["age", "note"], response.Json()!["errors"]!.AsObject().Select(e => e.Key).Order());
        (await Client("name").PostJson("/_testing/precognition", input)).AssertStatus(204);
        // note is optional, so only the failed reading stops the action, whatever the client accepts.
        (await app.Client().PostJson("/_testing/precognition", new { name = "Ada", age = 36, note = 5 })).AssertStatus(422);
        (await app.Client().Post("/_testing/precognition", new { Name = "Ada", Age = 36 })).AssertOk();
    }

    [Fact]
    public async Task Authorization_runs_and_other_routes_ignore_the_header()
    {
        var forbidden = (await Client().PostJson("/_testing/precognition", new { name = "forbidden", age = 36 })).AssertStatus(403);
        Assert.Equal("true", Header(forbidden, "Precognition"));
        (await Client().PostJson("/register", new { Name = "" })).AssertStatus(422);
        Assert.Null(Header(await Client().Get("/"), "Precognition"));
    }
}
