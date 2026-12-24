using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DotBlaze.Testing;
using Microsoft.Playwright;

namespace DotBlaze.Dusk;

/// <summary>
/// A browser window. Its methods line up steps that run in order; <c>await</c> runs them all:
/// <c>await browser.Visit("/login").Type("email", "a@b.c").Press("Log in").AssertPathIs("/home")</c>.
/// Steps wait until their element is there, and assertions until they are true, for up to <see cref="Timeout"/>.
/// <para>
/// Selectors are CSS. <c>@name</c> finds the element with the attribute <c>dusk="name"</c>, or the name a <see cref="Page"/> gave it.
/// Form fields are found by their <c>name</c>, buttons and links by their text.
/// </para>
/// </summary>
public sealed partial class Browser
{
    readonly string url, artifacts;
    readonly Func<string, object?, Task<string>> route;
    readonly ILocator? scope;
    readonly Browser? parent;
    readonly List<string> console = [];
    readonly List<string> errors = [];
    Dictionary<string, string> elements = [];
    (bool Accept, string? Text) dialogAnswer;
    string? lastDialog;
    Task pending = Task.CompletedTask;

    internal Browser(IPage page, string url, string artifacts, Func<string, object?, Task<string>> route)
    {
        (Page, this.url, this.artifacts, this.route) = (page, url, artifacts, route);
        page.SetDefaultTimeout((float)Timeout.TotalMilliseconds);
        page.Console += (_, m) => { lock (console) console.Add($"[{m.Type}] {m.Text}"); };
        page.PageError += (_, e) => { lock (console) { console.Add($"[exception] {e}"); errors.Add(e); } };
        page.Dialog += async (_, dialog) =>
        {
            lastDialog = dialog.Message;
            var (accept, text) = dialogAnswer;
            dialogAnswer = default;
            if (accept) await dialog.AcceptAsync(text); else await dialog.DismissAsync();
        };
    }

    Browser(Browser parent, ILocator scope, Dictionary<string, string> elements)
    {
        (Page, url, artifacts, route, this.parent, this.scope, Timeout) = (parent.Page, parent.url, parent.artifacts, parent.route, parent, scope, parent.Timeout);
        this.elements = new(parent.elements);
        foreach (var (name, selector) in elements) this.elements[name] = selector;
    }

    Browser Root => parent?.Root ?? this;

    /// <summary>Playwright's own page, for everything this class does not have. Await the browser first.</summary>
    public IPage Page { get; }

    /// <summary>How long steps and assertions wait. Default: 5 seconds.</summary>
    public TimeSpan Timeout { get; private set; } = TimeSpan.FromSeconds(5);

    // ---- the line of steps ----

    /// <summary>Run the steps so far.</summary>
    public TaskAwaiter GetAwaiter()
    {
        var steps = pending;
        pending = Task.CompletedTask;   // a failure is reported once
        return steps.GetAwaiter();
    }

    /// <summary>Add your own step: <c>browser.Then(async b => ...)</c>.</summary>
    public Browser Then(Func<Browser, Task> step) => Step(() => step(this));

    Browser Step(Func<Task> step)
    {
        var before = pending;
        pending = Run();
        return this;
        async Task Run() { await before; await step(); }
    }

    async Task<T> Read<T>(Func<Task<T>> read) { await this; return await read(); }

    public Browser WithTimeout(TimeSpan timeout) => Step(() => { Timeout = timeout; Page.SetDefaultTimeout((float)timeout.TotalMilliseconds); return Task.CompletedTask; });
    public Browser When(bool condition, Func<Browser, Browser> steps) => condition ? steps(this) : this;
    public Browser Pause(int milliseconds) => Step(() => Task.Delay(milliseconds));

    // ---- finding elements ----

    static bool IsSelector(string value) => value.Length > 0 && (value[0] is '@' or '#' or '.' or '[' or '*' || value.IndexOfAny([' ', '>', ':', '[']) > 0);

    string Css(string selector) => Names().Replace(selector, m => elements.TryGetValue(m.Value, out var known) ? Css(known) : $"[dusk=\"{m.Groups[1].Value}\"]");
    ILocator All(string selector) => scope is null ? Page.Locator(Css(selector)) : scope.Locator(Css(selector));
    ILocator One(string selector) => All(selector).First;
    ILocator Field(string field) => One(FieldSelector(field));
    static string FieldSelector(string field) => IsSelector(field) ? field : $"[name=\"{field.Replace("\"", "\\\"")}\" i]";
    ILocator Whole => scope ?? Page.Locator("body");

    ILocator ByText(AriaRole role, string text) => IsSelector(text) && text[0] is '@' or '#' or '.' or '[' ? One(text)
        : (scope is null ? Page.GetByRole(role, new() { Name = text, Exact = true }) : scope.GetByRole(role, new() { Name = text, Exact = true })).First;

    /// <summary>Playwright's locator for a selector, with the names of this page.</summary>
    public ILocator Element(string selector) => One(selector);

    [GeneratedRegex(@"(?<![\w""'=])@([\w-]+)")]
    private static partial Regex Names();

    // ---- pages ----

    public Browser Visit(string path) => Step(async () => await Page.GotoAsync(path));
    public Browser Visit(Page page) => Visit(page.Url).On(page);
    /// <summary>The browser is on this page now, e.g. after a click: check it, and use its element names.</summary>
    public Browser On(Page page)
    {
        Step(() => { elements = new(page.Elements); return Task.CompletedTask; });
        return page.Assert(this);
    }
    /// <summary>Visit a named route.</summary>
    public Browser VisitRoute(string name, object? parameters = null) => Step(async () => await Page.GotoAsync(await route(name, parameters)));
    public Browser Back() => Step(async () => await Page.GoBackAsync());
    public Browser Forward() => Step(async () => await Page.GoForwardAsync());
    public Browser Refresh() => Step(async () => await Page.ReloadAsync());
    public Browser Resize(int width, int height) => Step(() => Page.SetViewportSizeAsync(width, height));

    /// <summary>Do steps inside one element. Selectors only find what is in it.</summary>
    public Browser Within(string selector, Func<Browser, Browser> steps) => Step(async () => await steps(new Browser(this, One(selector), [])));
    public Browser Within(Component component, Func<Browser, Browser> steps) => Step(async () =>
        await steps(component.Assert(new Browser(this, One(component.Selector), component.Elements))));
    /// <summary>Do steps in an iframe.</summary>
    public Browser WithinFrame(string selector, Func<Browser, Browser> steps) => Step(async () => await steps(new Browser(this, One(selector).ContentFrame.Locator("body"), [])));

    // ---- logging in ----

    /// <summary>Log in without the login form, as a saved user. It leaves the current page; visit one afterwards.</summary>
    public Browser LoginAs(IAuthenticatable user, string? guard = null) => Step(async () =>
    {
        await LeavePage();
        var response = await Page.Context.APIRequest.GetAsync(url + TestingEndpoints.LoginUrl(user, guard));
        if (!response.Ok) throw new InvalidOperationException("LoginAs failed: " + await response.TextAsync());
    });

    /// <summary>Forget all cookies, which logs the user out. It leaves the current page; visit one afterwards.</summary>
    public Browser Logout() => Step(async () => { await LeavePage(); await Page.Context.ClearCookiesAsync(); });

    // A response still on its way to the page would set the old cookies again.
    Task LeavePage() => Page.GotoAsync("about:blank");

    // ---- forms ----

    public Browser Type(string field, string value) => Step(() => Field(field).FillAsync(value));
    public Browser Append(string field, string value) => Step(async () => { await Field(field).PressAsync("End"); await Field(field).PressSequentiallyAsync(value); });
    /// <summary>Type key by key, for fields that react to every key.</summary>
    public Browser TypeSlowly(string field, string value, int milliseconds = 100) => Step(async () =>
    {
        await Field(field).ClearAsync();
        await Field(field).PressSequentiallyAsync(value, new() { Delay = milliseconds });
    });
    public Browser Clear(string field) => Step(() => Field(field).ClearAsync());
    /// <summary>Choose options of a dropdown by value or text.</summary>
    public Browser Select(string field, params string[] values) => Step(async () => await Field(field).SelectOptionAsync(values));
    public Browser Check(string field, string? value = null) => Step(() => Choice(field, value).CheckAsync());
    public Browser Uncheck(string field, string? value = null) => Step(() => Choice(field, value).UncheckAsync());
    public Browser Radio(string field, string value) => Step(() => Choice(field, value).CheckAsync());
    // MVC forms have a hidden field with the same name beside a checkbox.
    ILocator Choice(string field, string? value) => IsSelector(field) ? One(field)
        : One($"input:is([type=checkbox], [type=radio]){FieldSelector(field)}" + (value is null ? "" : $"[value=\"{value.Replace("\"", "\\\"")}\"]"));
    public Browser Attach(string field, params string[] paths) => Step(() => Field(field).SetInputFilesAsync(paths));

    // ---- mouse and keyboard ----

    /// <summary>Click a button by its text (or a selector).</summary>
    public Browser Press(string button) => Step(() => ByText(AriaRole.Button, button).ClickAsync());
    public Browser ClickLink(string text) => Step(() => ByText(AriaRole.Link, text).ClickAsync());
    public Browser Click(string selector) => Step(() => One(selector).ClickAsync());
    public Browser DoubleClick(string selector) => Step(() => One(selector).DblClickAsync());
    public Browser RightClick(string selector) => Step(() => One(selector).ClickAsync(new() { Button = MouseButton.Right }));
    public Browser MouseOver(string selector) => Step(() => One(selector).HoverAsync());
    public Browser Drag(string from, string to) => Step(() => One(from).DragToAsync(One(to)));
    public Browser ScrollTo(string selector) => Step(() => One(selector).ScrollIntoViewIfNeededAsync());
    /// <summary>Press keys in an element, one after the other: <c>Keys("@search", "Control+A", "Delete")</c>.</summary>
    public Browser Keys(string selector, params string[] keys) => Step(async () => { foreach (var key in keys) await Field(selector).PressAsync(key); });

    /// <summary>Answer the next <c>alert</c>, <c>confirm</c>, or <c>prompt</c> with OK. Say it before the click that opens it; other dialogs are dismissed.</summary>
    public Browser AcceptDialog(string? text = null) => Step(() => { Root.dialogAnswer = (true, text); return Task.CompletedTask; });

    // ---- cookies and scripts ----

    public Browser Cookie(string name, string value) => Step(() => Page.Context.AddCookiesAsync([new() { Name = name, Value = value, Url = url }]));
    public Browser DeleteCookie(string name) => Step(() => Page.Context.ClearCookiesAsync(new() { Name = name }));
    public Browser Script(string javascript) => Step(async () => await Page.EvaluateAsync(javascript));
    public Task<T> Script<T>(string javascript) => Read(() => Page.EvaluateAsync<T>(javascript));

    // ---- reading (these also run the steps so far) ----

    public Task<string> Text(string selector) => Read(() => One(selector).InnerTextAsync());
    public Task<string> Value(string field) => Read(() => Field(field).InputValueAsync());
    public Task<string?> Attribute(string selector, string name) => Read(() => One(selector).GetAttributeAsync(name));
    public Task<int> Count(string selector) => Read(() => All(selector).CountAsync());
    public Task<string> Path() => Read(() => Task.FromResult(new Uri(Page.Url).AbsolutePath));

    // ---- waiting ----

    public Browser WaitFor(string selector, int? seconds = null) => Wait(One(selector), WaitForSelectorState.Visible, seconds);
    public Browser WaitUntilMissing(string selector, int? seconds = null) => Wait(One(selector), WaitForSelectorState.Hidden, seconds);
    Browser Wait(ILocator element, WaitForSelectorState state, int? seconds) => Step(() => element.WaitForAsync(new() { State = state, Timeout = seconds * 1000 }));
    public Browser WaitForText(string text, int? seconds = null) => Eventually($"see [{text}]", () => Sees(Whole, text), seconds);
    public Browser WaitForPath(string path, int? seconds = null) => Eventually($"be on path [{path}]", () => On(path), seconds, () => Page.Url);
    /// <summary>Wait until a JavaScript expression is true: <c>WaitUntil("window.ready")</c>.</summary>
    public Browser WaitUntil(string javascript, int? seconds = null) => Eventually($"find [{javascript}] true", () => Page.EvaluateAsync<bool>($"() => !!({javascript})"), seconds);

    // ---- artifacts ----

    /// <summary>Save a picture of the whole page as <c>{name}.png</c> in the artifacts folder.</summary>
    public Browser Screenshot(string name) => Step(async () => await Page.ScreenshotAsync(new() { Path = File(name, "png"), FullPage = true }));
    public Browser StoreSource(string name) => Step(async () => await System.IO.File.WriteAllTextAsync(File(name, "html"), await Page.ContentAsync()));
    public Browser StoreConsoleLog(string name) => Step(() => { lock (Root.console) System.IO.File.WriteAllLines(File(name, "log"), Root.console); return Task.CompletedTask; });

    string File(string name, string extension)
    {
        Directory.CreateDirectory(artifacts);
        return System.IO.Path.Combine(artifacts, $"{System.IO.Path.GetFileName(name)}.{extension}");
    }

    /// <summary>What the page looked like when a test failed. Problems here must not hide the failure.</summary>
    internal async Task<List<string>> Capture(string name)
    {
        pending = Task.CompletedTask;
        var files = new List<string>();
        foreach (var (step, extension) in new (Func<Browser>, string)[] { (() => Screenshot(name), "png"), (() => StoreSource(name), "html"), (() => StoreConsoleLog(name), "log") })
            try { await step(); files.Add(File(name, extension)); } catch (Exception e) when (e is PlaywrightException or TimeoutException or IOException) { }
        return files;
    }
}
