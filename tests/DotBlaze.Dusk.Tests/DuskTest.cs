using DotBlaze.Dusk;
using DotBlaze.Testing;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Models;

namespace DotBlaze.Dusk.Tests;

public sealed class LoginPage : Page
{
    public override string Url => "/login";
    public override Browser Assert(Browser browser) => base.Assert(browser).AssertTitleContains("Log in");
    public override Dictionary<string, string> Elements => new() { ["@email"] = "input[name=Email]", ["@submit"] = "form button[type=submit]" };
}

public sealed class Picker : Component
{
    public override string Selector => "#picker";
    public override Browser Assert(Browser browser) => browser.AssertVisible("@day");
    public override Dictionary<string, string> Elements => new() { ["@day"] = "button.day" };
}

/// <summary>The sample application in a real browser.</summary>
public class DuskTest(DuskApp<Program> app) : IClassFixture<DuskApp<Program>>, IAsyncLifetime
{
    static readonly TimeSpan Short = TimeSpan.FromMilliseconds(400);

    public Task InitializeAsync() => app.RefreshDatabase();
    public Task DisposeAsync() => Task.CompletedTask;

    Task<User> NewUser(string email) => app.Run(async () =>
        await User.Factory().Create(new { Email = email, Password = Hash.Make("password123"), EmailVerifiedAt = DateTime.UtcNow }));

    [Fact]
    public async Task A_visitor_registers_logs_out_and_logs_in()
    {
        await app.Browse(browser => browser.Visit("/register")
            .AssertGuest()
            .Type("name", "Ali").Type("email", "ali@example.com").Type("password", "password123").Type("passwordconfirmation", "password123")
            .Press("Register")
            .AssertPathIs("/verify-email").AssertAuthenticated()
            .Logout().AssertGuest()
            .Visit(new LoginPage())
            .Type("@email", "ali@example.com").Type("Password", "wrong-password").Click("@submit")
            .AssertPathIs("/login").AssertInputValue("@email", "ali@example.com").AssertGuest()
            .Type("Password", "password123").Check("Remember").AssertChecked("Remember").Press("Log in")
            .WaitForPath("/verify-email").AssertAuthenticated());
        // Links in mails go to the address the browser uses.
        var mail = app.Services.GetRequiredService<ArrayTransport>().Messages.Last(m => m.To.Mailboxes.Any(a => a.Address == "ali@example.com"));
        var link = System.Text.RegularExpressions.Regex.Match(mail.TextBody, @"http\S+/verify-email/\S+").Value;
        Assert.StartsWith(app.Url, link);
        await app.Browse(browser => browser.LoginAs(new User { Id = 1 }).Visit(link).AssertPathIs("/posts").AssertQueryStringHas("verified", "1"));
        await app.AssertDatabaseHas("users", new { email = "ali@example.com" });
    }

    [Fact]
    public async Task Two_windows_have_their_own_user()
    {
        var (first, second) = (await NewUser("one@example.com"), await NewUser("two@example.com"));
        await app.Browse(async (one, two) =>
        {
            await one.LoginAs(first).Visit("/posts").AssertAuthenticatedAs(first);
            await two.Visit("/posts").AssertGuest().LoginAs(second).AssertAuthenticatedAs(second);
            await one.AssertAuthenticatedAs(first);
        });
    }

    [Fact]
    public async Task Logout_is_not_undone_by_requests_of_the_page()
    {
        var user = await NewUser("busy@example.com");
        for (var i = 0; i < 5; i++)
            await app.Browse(browser => browser.LoginAs(user).Visit("/posts").AssertAuthenticated()
                .Script("setInterval(() => fetch('/posts'), 2)").Pause(200)
                .Logout().Pause(300).AssertGuest());
    }

    const string Html = """
        <title>Lab</title><h1>Hello <b>World</b></h1><p hidden id="secret">Hidden</p><p id="empty"></p>
        <a href="#there">Jump</a>
        <form onsubmit="return false">
          <input name="Name" value="Ann"><input name="Email" disabled>
          <input type="hidden" name="Terms" value="false"><input type="checkbox" name="Terms" value="true">
          <input type="radio" name="Size" value="s"><input type="radio" name="Size" value="l" checked>
          <select name="Color"><option value="r">Red</option><option value="b">Blue</option></select>
          <input type="file" name="Photo">
        </form>
        <button dusk="late" data-id="7" aria-label="Late" onclick="setTimeout(() => out.textContent = 'Done', 200)">Late</button>
        <button onclick="out.textContent = confirm('Sure?') ? 'Yes' : 'No'">Ask</button><button disabled>Off</button>
        <p id="out"></p>
        <div id="picker"><button class="day" onclick="out.textContent = 'inner'">Day</button></div><button class="day">Other</button>
        <iframe srcdoc="<p>Framed</p>"></iframe>
        """;

    Task Lab(Func<Browser, Browser> steps) => app.Browse(b => steps(b.Visit("/login").Then(x => x.Page.SetContentAsync(Html)).WithTimeout(TimeSpan.FromSeconds(3))));

    [Fact]
    public Task Assertions_hold_when_they_are_true() => Lab(b => b
        .AssertTitle("Lab").AssertSee("Hello World").AssertDontSee("Hidden").AssertSeeIn("h1", "World").AssertDontSeeIn("h1", "Done").AssertSeeNothingIn("#empty")
        .AssertSeeLink("Jump").AssertDontSeeLink("Fly").ClickLink("Jump").AssertFragmentIs("there").AssertSourceHas("id=\"secret\"").AssertSourceMissing("nowhere-text")
        .AssertPresent("#secret").AssertMissing("#secret").AssertNotPresent("#nothing").AssertCount("button.day", 2)
        .AssertDataAttribute("@late", "id", "7").AssertAriaAttribute("@late", "label", "Late").AssertAttributeContains("@late", "onclick", "Done").AssertAttributeMissing("@late", "title")
        .AssertInputValue("name", "Ann").Append("name", "a").AssertInputValue("name", "Anna").TypeSlowly("name", "Bob", 1).AssertFocused("name").Clear("name").AssertInputValueIsNot("name", "Bob")
        .AssertNotChecked("Terms").Check("Terms").AssertChecked("Terms").Uncheck("Terms").AssertNotChecked("Terms")
        .AssertRadioSelected("Size", "l").Radio("Size", "s").AssertRadioSelected("Size", "s").AssertRadioNotSelected("Size", "l")
        .AssertSelected("Color", "r").Select("Color", "b").AssertSelected("Color", "b").AssertNotSelected("Color", "r").AssertSelectHasOptions("Color", "r", "b").AssertSelectMissingOption("Color", "g")
        .AssertDisabled("Email").AssertEnabled("Name").AssertButtonDisabled("Off").AssertButtonEnabled("Late")
        .Press("Late").AssertSeeIn("#out", "Done")
        .Press("Ask").AssertDialogOpened("Sure?").AssertSeeIn("#out", "No").AcceptDialog().Press("Ask").AssertSeeIn("#out", "Yes")
        .Within(new Picker(), p => p.Click("@day")).AssertSeeIn("#out", "inner").Within("#picker", p => p.AssertSee("Day").AssertDontSee("Other"))
        .WithinFrame("iframe", f => f.AssertSee("Framed"))
        .Cookie("flavour", "oat").AssertCookieValue("flavour", "oat").DeleteCookie("flavour").AssertCookieMissing("flavour")
        .AssertScript("document.title", "Lab").Script("window.ready = true").WaitUntil("window.ready").AssertNoJavaScriptErrors()
        .AssertPathBeginsWith("/log").AssertPathIsNot("/posts").AssertRouteIs("login").VisitRoute("register").AssertRouteIs("register"));

    [Fact]
    public async Task Values_can_be_read()
    {
        await app.Browse(async b =>
        {
            await b.Visit("/login?page=2").AssertQueryStringHas("page", "2").AssertQueryStringMissing("sort").Then(x => x.Page.SetContentAsync(Html));
            Assert.Equal("Hello World", await b.Text("h1"));
            Assert.Equal("Zoe", await b.Type("name", "Zoe").Value("name"));
            Assert.Equal("7", await b.Attribute("@late", "data-id"));
            Assert.Equal(2, await b.Count("button.day"));
            Assert.Equal(3, await b.Script<int>("1 + 2"));
            Assert.Equal("/login", await b.Path());
        });
    }

    public static TheoryData<string, Func<Browser, Browser>> False => new()
    {
        { "see [Nope]", b => b.AssertSee("Nope") }, { "stop seeing [Hello]", b => b.AssertDontSee("Hello") },
        { "path [/posts]", b => b.AssertPathIs("/posts") }, { "leave path", b => b.AssertPathIsNot("/login") }, { "title", b => b.AssertTitle("Other") },
        { "see the link", b => b.AssertSeeLink("Fly") }, { "visible", b => b.AssertVisible("#secret") }, { "hidden", b => b.AssertMissing("h1") },
        { "find [#nothing]", b => b.AssertPresent("#nothing") }, { "find no [#secret]", b => b.AssertNotPresent("#secret") }, { "Found: [2]", b => b.AssertCount("button.day", 3) },
        { "Found: [7]", b => b.AssertDataAttribute("@late", "id", "8") }, { "be missing", b => b.AssertAttributeMissing("@late", "aria-label") }, { "Found: [Ann]", b => b.AssertInputValue("name", "Bob") },
        { "checked", b => b.AssertChecked("Terms") }, { "not checked", b => b.AssertNotChecked("Size", "l") }, { "not checked", b => b.AssertNotChecked("Missing") },
        { "selected", b => b.AssertSelected("Color", "b") }, { "not selected", b => b.AssertNotSelected("Color", "r") }, { "options", b => b.AssertSelectHasOptions("Color", "g") },
        { "no option", b => b.AssertSelectMissingOption("Color", "r") }, { "enabled", b => b.AssertEnabled("Email") }, { "disabled", b => b.AssertDisabled("Name") },
        { "dialog", b => b.AssertDialogOpened("Sure?") }, { "Found: [\"Lab\"]", b => b.AssertScript("document.title", "x") }, { "cookie", b => b.AssertHasCookie("flavour") },
        { "query string", b => b.AssertQueryStringHas("page") }, { "be logged in", b => b.AssertAuthenticated() }, { "boom", b => b.Script("setTimeout(() => { throw new Error('boom') })").Pause(200).AssertNoJavaScriptErrors() },
        { "Timeout", b => b.Click("#nothing") },
    };

    [Theory, MemberData(nameof(False), DisableDiscoveryEnumeration = true)]
    public async Task Assertions_fail_when_they_are_false(string message, Func<Browser, Browser> assertion)
    {
        var failure = await Assert.ThrowsAsync<AssertionFailedException>(() => Lab(b => assertion(b.WithTimeout(Short))));
        Assert.Contains(message, failure.Message);
        Assert.Contains("/login", failure.Message);
        var picture = failure.Message.Split("Saved: ")[1].Split(", ")[0];
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], File.ReadAllBytes(picture)[..4]);
    }

    [Fact]
    public async Task A_step_nobody_awaited_still_fails_the_test()
    {
        var failure = await Assert.ThrowsAsync<AssertionFailedException>(() => app.Browse(b => { b.WithTimeout(Short).Visit("/login").AssertSee("Nope"); return Task.CompletedTask; }));
        Assert.Contains("see [Nope]", failure.Message);
    }
}
