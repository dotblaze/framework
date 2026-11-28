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
    public async Task Layout_marks_the_current_section_with_RouteIs()
    {
        var user = await app.Run(() => User.Factory().Create());
        var client = app.Client().ActingAs(user);
        const string active = "class=\"font-semibold text-blue-700\">Posts</a>";

        (await client.Get("/posts")).AssertOk().AssertSee(active, escape: false);
        (await client.Get("/posts/create")).AssertOk().AssertSee(active, escape: false);   // "posts.*"
        (await client.Get("/notifications")).AssertOk().AssertDontSee(active, escape: false);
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

[Collection("app")]
public class SessionLocaleAndPasswordConfirmTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task The_language_is_kept_in_the_session_and_survives_login()
    {
        var client = app.Client();
        (await client.Get("/?lang=id")).AssertOk().AssertSee("Selamat datang di SampleApp").AssertSee("<html lang=\"id\">", escape: false);
        (await client.Get("/")).AssertSee("Baca tulisan");                       // from the session

        // Validation messages follow the culture.
        (await client.Post("/login", new { Email = "", Password = "" })).AssertSessionHasErrors("Email");
        var page = await client.Get("/login");
        page.AssertDontSeeText("must not be empty").AssertSeeText("tidak boleh kosong");

        // Logging in keeps the session data (with a new session id).
        var user = await app.Run(() => User.Factory().Create());
        (await client.ActingAs(user).Get("/")).AssertSee("Selamat datang di SampleApp");
        (await client.Get("/?lang=en")).AssertSee("Welcome to SampleApp");

        (await app.Client().Get("/")).AssertSee("Welcome to SampleApp");           // other visitors are unaffected
    }

    [Fact]
    public async Task Settings_ask_for_the_password_again_before_deleting_the_account()
    {
        var user = await app.Run(async () => await User.Factory().Has(Post.Factory().Count(2)).Create());
        var client = app.Client().ActingAs(user);

        (await client.Get("/settings")).AssertRedirect("/confirm-password");
        (await client.Get("/confirm-password")).AssertOk().AssertSee("Confirm your password");
        (await client.Post("/confirm-password", new { password = "wrong" })).AssertRedirect().AssertSessionHasErrors("Password");
        (await client.Post("/confirm-password", new { password = "password" })).AssertRedirect("/settings");

        (await client.Get("/settings")).AssertOk().AssertSee("Deleting your account also deletes your 2 posts.");
        (await client.GetJson("/settings")).AssertOk();

        (await client.Delete("/settings/account")).AssertRedirect("/").AssertSessionHas("status", "Your account has been deleted.");
        await app.AssertModelMissing(user);
        await app.AssertDatabaseMissing("posts", new { user_id = user.Id });
        (await client.Get("/posts")).AssertRedirect("/login");

        // JSON requests get 423 until the password is confirmed.
        var other = await app.Run(() => User.Factory().Create());
        (await app.Client().ActingAs(other).GetJson("/settings")).AssertStatus(423);
    }
}

[Collection("app")]
public class ComponentTagTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Components_slots_and_live_tags_render()
    {
        var home = (await app.Client().Get("/")).AssertOk();
        home.AssertSee("live:lazy", escape: false).AssertSee("data-title>Counters</h2>", escape: false);
        Assert.Matches("<button type=\"button\" live:click=\"Add\" class=\"text-sm text-indigo-600\">Add counter</button>", home.Body);   // disabled="@false" leaves no attribute

        var group = await app.Client().Live("/", "counter-group");
        for (var i = 0; i < 4; i++) await group.Call("Add");
        group.AssertSet("Counters", 5);
        Assert.Contains("disabled=\"disabled\">Add counter</button>", group.Html);   // disabled="@true"

        var user = await app.Run(() => User.Factory().Create());
        var client = app.Client().ActingAs(user).FollowingRedirects();
        var created = await client.Post("/posts", new { Title = "With a flash", Body = "Body" });
        created.AssertSee("<div x-data=\"{ open: true }\" x-show=\"open\" class=\"mb-4 flex justify-between rounded p-3 bg-green-100 text-green-800\" role=\"alert\">", escape: false)
            .AssertDontSee("attributes=", escape: false)
            .AssertSee("aria-label=\"Close\"", escape: false).AssertSeeText("Post created.");

        await client.Post("/confirm-password", new { password = "password" });
        var settings = await client.Get("/settings");
        settings.AssertSee("<section class=\"mb-6 rounded border bg-white p-6 border-red-200\" data-danger-zone>", escape: false)
            .AssertSee("<h2 class=\"text-lg font-semibold\">Delete account</h2>", escape: false);
    }
}
