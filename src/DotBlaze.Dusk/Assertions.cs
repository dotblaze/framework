using System.Text.Json;
using DotBlaze.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Playwright;

namespace DotBlaze.Dusk;

public sealed partial class Browser
{
    /// <summary>Check again and again until it is true or the time is up.</summary>
    Browser Eventually(string expectation, Func<Task<bool>> check, int? seconds = null, Func<string>? found = null) => Step(async () =>
    {
        var limit = seconds is { } s ? TimeSpan.FromSeconds(s) : Timeout;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        while (true)
        {
            try { if (await check()) return; }
            catch (PlaywrightException e) when (e.Message.Contains("context was destroyed", StringComparison.Ordinal) || e.Message.Contains("navigat", StringComparison.OrdinalIgnoreCase)) { }   // the page is changing
            if (System.Diagnostics.Stopwatch.GetElapsedTime(started) > limit)
                throw new AssertionFailedException($"Failed to {expectation} within {limit.TotalSeconds:0.#} seconds.{(found is null ? "" : $" Found: [{found()}].")}");
            await Task.Delay(50);
        }
    });

    static async Task<bool> Exists(ILocator element) => await element.CountAsync() > 0;
    static async Task<bool> Sees(ILocator element, string text) => await Exists(element) && (await element.InnerTextAsync()).Contains(text, StringComparison.Ordinal);
    bool OnPath(string pattern, string path) => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern, path, ignoreCase: false);
    Task<bool> On(string path) => Task.FromResult(Uri.TryCreate(Page.Url, UriKind.Absolute, out var uri) && OnPath(path, uri.AbsolutePath));
    Uri Address => new(Page.Url);

    // ---- the page ----

    public Browser AssertTitle(string title) => Eventually($"have the title [{title}]", async () => await Page.TitleAsync() == title);
    public Browser AssertTitleContains(string title) => Eventually($"have a title with [{title}]", async () => (await Page.TitleAsync()).Contains(title, StringComparison.Ordinal));
    /// <summary>The path, where <c>*</c> stands for anything: <c>AssertPathIs("/posts/*")</c>.</summary>
    public Browser AssertPathIs(string path) => Eventually($"be on path [{path}]", () => On(path), null, () => Page.Url);
    public Browser AssertPathIsNot(string path) => Eventually($"leave path [{path}]", async () => !await On(path));
    public Browser AssertPathBeginsWith(string path) => AssertPathIs(path + "*");
    public Browser AssertRouteIs(string name, object? parameters = null) => Eventually($"be on route [{name}]",
        async () => await On(new Uri(Address, await route(name, parameters)).AbsolutePath), null, () => Page.Url);
    public Browser AssertQueryStringHas(string name, string? value = null) => Eventually($"have [{name}{(value is null ? "" : "=" + value)}] in the query string",
        () => Task.FromResult(QueryHelpers.ParseQuery(Address.Query).TryGetValue(name, out var found) && (value is null || found == value)), null, () => Page.Url);
    public Browser AssertQueryStringMissing(string name) => Eventually($"have no [{name}] in the query string", () => Task.FromResult(!QueryHelpers.ParseQuery(Address.Query).ContainsKey(name)), null, () => Page.Url);
    public Browser AssertFragmentIs(string fragment) => Eventually($"have the fragment [{fragment}]", () => Task.FromResult(Address.Fragment.TrimStart('#') == fragment.TrimStart('#')), null, () => Page.Url);

    // ---- text ----

    /// <summary>The text is visible on the page (or in the element of <c>Within</c>).</summary>
    public Browser AssertSee(string text) => Eventually($"see [{text}]", () => Sees(Whole, text));
    public Browser AssertDontSee(string text) => Eventually($"stop seeing [{text}]", async () => !await Sees(Whole, text));
    public Browser AssertSeeIn(string selector, string text) => Eventually($"see [{text}] in [{selector}]", () => Sees(One(selector), text));
    public Browser AssertDontSeeIn(string selector, string text) => Eventually($"stop seeing [{text}] in [{selector}]", async () => !await Sees(One(selector), text));
    public Browser AssertSeeNothingIn(string selector) => Eventually($"find [{selector}] empty", async () => await Exists(One(selector)) && string.IsNullOrWhiteSpace(await One(selector).InnerTextAsync()));
    public Browser AssertSeeLink(string text) => Eventually($"see the link [{text}]", () => ByText(AriaRole.Link, text).IsVisibleAsync());
    public Browser AssertDontSeeLink(string text) => Eventually($"stop seeing the link [{text}]", async () => !await ByText(AriaRole.Link, text).IsVisibleAsync());
    public Browser AssertSourceHas(string code) => Eventually($"have [{code}] in the source", async () => (await Page.ContentAsync()).Contains(code, StringComparison.Ordinal));
    public Browser AssertSourceMissing(string code) => Eventually($"have no [{code}] in the source", async () => !(await Page.ContentAsync()).Contains(code, StringComparison.Ordinal));

    // ---- elements ----

    public Browser AssertVisible(string selector) => Eventually($"find [{selector}] visible", () => One(selector).IsVisibleAsync());
    /// <summary>The element is hidden or not there at all.</summary>
    public Browser AssertMissing(string selector) => Eventually($"find [{selector}] hidden", async () => !await One(selector).IsVisibleAsync());
    /// <summary>The element is in the page, visible or not.</summary>
    public Browser AssertPresent(string selector) => Eventually($"find [{selector}]", () => Exists(All(selector)));
    public Browser AssertNotPresent(string selector) => Eventually($"find no [{selector}]", async () => !await Exists(All(selector)));
    public Browser AssertCount(string selector, int count)
    {
        var found = 0;
        return Eventually($"find [{selector}] {count} times", async () => (found = await All(selector).CountAsync()) == count, null, () => found.ToString());
    }
    public Browser AssertAttribute(string selector, string name, string value) => Attribute(selector, name, $"be [{value}]", v => v == value);
    public Browser AssertAttributeContains(string selector, string name, string value) => Attribute(selector, name, $"contain [{value}]", v => v?.Contains(value, StringComparison.Ordinal) == true);
    public Browser AssertAttributeMissing(string selector, string name) => Attribute(selector, name, "be missing", v => v is null);
    public Browser AssertAriaAttribute(string selector, string name, string value) => AssertAttribute(selector, "aria-" + name, value);
    public Browser AssertDataAttribute(string selector, string name, string value) => AssertAttribute(selector, "data-" + name, value);
    Browser Attribute(string selector, string name, string expectation, Func<string?, bool> check)
    {
        string? found = null;
        return Eventually($"find attribute [{name}] of [{selector}] to {expectation}", async () => await Exists(One(selector)) && check(found = await One(selector).GetAttributeAsync(name)), null, () => found ?? "");
    }

    // ---- forms ----

    public Browser AssertInputValue(string field, string value)
    {
        var found = "";
        return Eventually($"find [{value}] in [{field}]", async () => await Exists(Field(field)) && (found = await Field(field).InputValueAsync()) == value, null, () => found);
    }
    public Browser AssertInputValueIsNot(string field, string value) => Eventually($"find something other than [{value}] in [{field}]", async () => await Exists(Field(field)) && await Field(field).InputValueAsync() != value);
    public Browser AssertChecked(string field, string? value = null) => Eventually($"find [{field}] checked", async () => await Exists(Choice(field, value)) && await Choice(field, value).IsCheckedAsync());
    public Browser AssertNotChecked(string field, string? value = null) => Eventually($"find [{field}] not checked", async () => await Exists(Choice(field, value)) && !await Choice(field, value).IsCheckedAsync());
    public Browser AssertRadioSelected(string field, string value) => AssertChecked(field, value);
    public Browser AssertRadioNotSelected(string field, string value) => AssertNotChecked(field, value);
    public Browser AssertSelected(string field, string value) => Eventually($"find [{value}] selected in [{field}]", async () => (await Options(field, "o.selected")).Contains(value));
    public Browser AssertNotSelected(string field, string value) => Eventually($"find [{value}] not selected in [{field}]", async () => await Exists(Field(field)) && !(await Options(field, "o.selected")).Contains(value));
    public Browser AssertSelectHasOptions(string field, params string[] values) => Eventually($"find the options [{string.Join(", ", values)}] in [{field}]", async () => values.Except(await Options(field, "true")).Count() == 0);
    public Browser AssertSelectMissingOption(string field, string value) => Eventually($"find no option [{value}] in [{field}]", async () => await Exists(Field(field)) && !(await Options(field, "true")).Contains(value));
    async Task<string[]> Options(string field, string filter) => await Exists(Field(field)) ? await Field(field).EvaluateAsync<string[]>($"s => [...s.options].filter(o => {filter}).map(o => o.value)") : [];
    public Browser AssertEnabled(string field) => Eventually($"find [{field}] enabled", async () => await Exists(Field(field)) && await Field(field).IsEnabledAsync());
    public Browser AssertDisabled(string field) => Eventually($"find [{field}] disabled", async () => await Exists(Field(field)) && await Field(field).IsDisabledAsync());
    public Browser AssertButtonEnabled(string button) => Eventually($"find the button [{button}] enabled", async () => await Exists(ByText(AriaRole.Button, button)) && await ByText(AriaRole.Button, button).IsEnabledAsync());
    public Browser AssertButtonDisabled(string button) => Eventually($"find the button [{button}] disabled", async () => await Exists(ByText(AriaRole.Button, button)) && await ByText(AriaRole.Button, button).IsDisabledAsync());
    public Browser AssertFocused(string field) => Eventually($"find [{field}] focused", async () => await Exists(Field(field)) && await Field(field).EvaluateAsync<bool>("e => e === document.activeElement"));

    // ---- everything else ----

    public Browser AssertDialogOpened(string message) => Eventually($"get the dialog [{message}]", () => Task.FromResult(Root.lastDialog == message), null, () => Root.lastDialog ?? "none");
    /// <summary>A JavaScript expression has this value.</summary>
    public Browser AssertScript(string javascript, object? value = null)
    {
        var (expected, found) = (JsonSerializer.Serialize(value ?? true), "");
        return Eventually($"find [{javascript}] to be [{expected}]", async () => (found = await Page.EvaluateAsync<string?>($"() => JSON.stringify({javascript}) ?? null") ?? "undefined") == expected, null, () => found);
    }
    /// <summary>No script of the page threw an exception so far.</summary>
    public Browser AssertNoJavaScriptErrors() => Step(() =>
    {
        lock (Root.console) return Root.errors.Count == 0 ? Task.CompletedTask : throw new AssertionFailedException("JavaScript errors:\n" + string.Join("\n", Root.errors));
    });

    async Task<string?> CookieValue(string name) => (await Page.Context.CookiesAsync([url])).FirstOrDefault(c => c.Name == name)?.Value;
    public Browser AssertHasCookie(string name) => Eventually($"have the cookie [{name}]", async () => await CookieValue(name) is not null);
    public Browser AssertCookieMissing(string name) => Eventually($"have no cookie [{name}]", async () => await CookieValue(name) is null);
    public Browser AssertCookieValue(string name, string value) => Eventually($"have the cookie [{name}] with [{value}]", async () => await CookieValue(name) == value);

    async Task<string> CurrentUser(string? guard)
    {
        var response = await Page.Context.APIRequest.GetAsync($"{url}{TestingEndpoints.User}?guard={guard}");
        return response.Ok ? await response.TextAsync() : throw new InvalidOperationException("The logged-in user is unknown: " + await response.TextAsync());
    }
    public Browser AssertAuthenticated(string? guard = null) => Eventually("be logged in", async () => await CurrentUser(guard) != "");
    public Browser AssertGuest(string? guard = null) => Eventually("be logged out", async () => await CurrentUser(guard) == "");
    public Browser AssertAuthenticatedAs(IAuthenticatable user, string? guard = null) => Eventually($"be logged in as {user.GetType().Name} {user.GetAuthIdentifier()}", async () => await CurrentUser(guard) == TestingEndpoints.Describe(user));
}
