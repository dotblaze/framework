using DotBlaze;
using DotBlaze.Testing;
using SampleApp.Database.Factories;
using SampleApp.Models;
using SampleApp.Notifications;

namespace SampleApp.Tests;

/// <summary>The DotBlaze.Testing API against the sample app: ActingAs, fluent assertions, fakes, database assertions, live components.</summary>
[Collection("app")]
public class TestingPackageTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Acting_as_a_user_creating_a_post_with_fakes_reaching_the_request()
    {
        var notifications = Notification.Fake();
        var user = await app.Run(() => User.Factory().Create());

        var client = app.Client().ActingAs(user);
        (await client.Get("/posts/create")).AssertOk().AssertSee("Title");

        var response = await client.Post("/posts", new { Title = "  Written in a test ", Body = "Body" });
        var post = await app.Run(() => Post.Where(p => p.Title == "Written in a test").FirstOrFail());
        response.AssertRedirect($"/posts/{post.Id}").AssertRedirectToRoute("posts.show", new { post = post.Id }).AssertSessionHas("status", "Post created.");
        await app.AssertDatabaseHas("posts", new { title = "Written in a test", user_id = user.Id });
        await app.AssertModelExists(post);

        // Notification.Fake() made in the test applied inside the request.
        notifications.AssertSentTo<PostPublished>(user, n => n.Post.Id == post.Id);

        (await app.Client().ActingAs(user).FollowingRedirects().Get("/posts")).AssertOk().AssertSeeText("Written in a test");

        (await client.Delete($"/posts/{post.Id}")).AssertRedirect("/posts");
        await app.AssertModelMissing(post);
    }

    [Fact]
    public async Task Validation_errors_old_input_and_json()
    {
        var user = await app.Run(() => User.Factory().Create());
        var client = app.Client().ActingAs(user);

        (await client.Post("/posts", new { Title = "", Body = "Kept" }))
            .AssertRedirect().AssertSessionHasErrors("Title").AssertValid("Body").AssertOldInput("Body", "Kept");

        (await client.PostJson("/posts", new { Title = "" }))
            .AssertJsonValidationErrors("Title", "Body")
            .AssertJsonPath("errors.Title.0", "'Title' must not be empty.");

        (await client.WithoutCsrfToken().Post("/posts", new { Title = "x", Body = "y" })).AssertStatus(419);
    }

    [Fact]
    public async Task Guests_unverified_users_and_the_json_api()
    {
        await app.RefreshDatabase();
        (await app.Client().Get("/posts")).AssertRedirect("/login");

        var unverified = await app.Run(() => User.Factory<UserFactory>().Unverified().Create());
        (await app.Client().ActingAs(unverified).Get("/posts")).AssertRedirectToRoute("verification.notice");

        var author = await app.Run(() => User.Factory().Create());
        await app.Run(() => Post.Factory().For(author).Set(new { Title = "Api post" }).Create());
        (await app.Client().GetJson("/api/posts"))
            .AssertOk()
            .AssertHeader("X-RateLimit-Limit", "60")
            .AssertJson(new { currentPage = 1 })
            .AssertJsonPath("items.0.title", "Api post")
            .AssertJsonCount(1, "items");
        (await app.Client().GetJson("/api/posts/999999")).AssertNotFound();
        await app.AssertDatabaseCount("users", await app.Run(() => DB.Table("users").Count()));

        var failed = Assert.Throws<AssertionFailedException>(() => (app.Client().Get("/").GetAwaiter().GetResult()).AssertSee("Not on the page"));
        Assert.Contains("Expected to see [Not on the page]", failed.Message);
        await Assert.ThrowsAsync<AssertionFailedException>(() => app.AssertDatabaseHas("posts", new { title = "never written" }));
    }

    [Fact]
    public async Task Live_components()
    {
        var counter = await app.Client().Live("/", "counter");
        await counter.Call("Increment");
        counter.AssertSet("Count", 1).AssertStatus(200);

        var user = await app.Run(() => User.Factory().Create());
        var form = await app.Client().ActingAs(user).Live("/posts/create", "post-form");
        await form.Call("Save");
        form.AssertHasErrors("Title", "Body");
        await form.Set(new { Title = "Live", Body = "From LiveTester" });
        await form.Call("Save");
        form.AssertHasNoErrors().AssertRedirect();
    }
}
