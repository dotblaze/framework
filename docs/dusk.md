# Dusk

- [Introduction](#introduction)
- [Complete Example: Logging In](#complete-example)
- [Installation](#installation)
- [The Application](#the-application)
- [Using the Browser](#using-the-browser)
    - [Selectors](#selectors)
    - [Navigation](#navigation)
    - [Forms](#forms)
    - [Mouse and Keyboard](#mouse-and-keyboard)
    - [Dialogs](#dialogs)
    - [Parts of a Page and Frames](#parts-of-a-page-and-frames)
    - [Logging In](#logging-in)
    - [Reading Values and Scripts](#reading-values-and-scripts)
    - [Several Browsers](#several-browsers)
- [Waiting](#waiting)
- [Assertions](#assertions)
- [Pages](#pages)
- [Components](#components)
- [Failures](#failures)
- [Continuous Integration](#continuous-integration)

<a name="introduction"></a>

## Introduction

`DotBlaze.Dusk` tests your application in a real browser: JavaScript, [Live components](live.md), dialogs, and uploads. It starts the application on a free local port and drives Chromium with [Playwright](https://playwright.dev/dotnet/). [HTTP tests](http-tests.md) are faster; use them for everything that does not need a browser.

<a name="installation"></a>

## Installation

Add the package to your test project (`dotblaze make:test` creates one):

```shell
dotnet add package DotBlaze.Dusk
```

The first test downloads the matching Chromium. To use an installed Chrome or Chromium, set `DUSK_BROWSER_PATH` to its executable.

<a name="the-application"></a>

## The Application

`DuskApp<Program>` is a [`TestApp`](testing.md) that listens on a port. It has the same settings (a new SQLite database, the `array` mailer, the `sync` queue) and helpers: `RefreshDatabase`, `Run`, `AssertDatabaseHas`. `app:url` is the address it listens on, so links in mails work.

Override these methods in your own subclass:

| Method | Purpose |
|---|---|
| `Settings(settings)` | Configuration, as in `TestApp`. |
| `WindowOptions()` | Playwright's `BrowserNewContextOptions`: window size (default 1920 x 1080), language, permissions. |
| `LaunchOptions()` | Playwright's `BrowserTypeLaunchOptions`. |
| `ArtifactsPath` | The folder for screenshots. Default: `dusk` beside the test assembly. |

> [!WARNING]
> Fakes such as `Mail.Fake()` do not reach the application, because requests come in over the network. Check the database, or read `app.Services.GetRequiredService<ArrayTransport>().Messages`.

<a name="using-the-browser"></a>

## Using the Browser

`app.Browse` opens a window with its own cookies. The methods line up steps, which run in order:

```csharp
await app.Browse(browser => browser
    .Visit("/posts/create")
    .Type("Title", "Hello")
    .Press("Save")
    .AssertSee("Hello"));
```

For your own code between steps, use an async function and `await` the browser:

```csharp
await app.Browse(async browser =>
{
    await browser.Visit("/posts").ClickLink("New post");
    var path = await browser.Path();
});
```

<a name="selectors"></a>

### Selectors

Selectors are CSS. The best ones do not depend on style or text: give the element a `dusk` attribute and find it with `@`:

```html
<button dusk="save">Save</button>
```

```csharp
browser.Click("@save");
```

Form methods also take the field's `name`, in any letter case. `Press` and `ClickLink` take the exact text of a button or link.

<a name="navigation"></a>

### Navigation

`Visit(path)`, `VisitRoute(name, parameters)`, `Back()`, `Forward()`, `Refresh()`, `Resize(width, height)`.

<a name="forms"></a>

### Forms

| Method | Does |
|---|---|
| `Type(field, value)`, `Append(field, value)`, `Clear(field)` | Replace, extend, or empty the text. |
| `TypeSlowly(field, value, milliseconds)` | Type key by key. |
| `Select(field, values)` | Choose options by value or text. |
| `Check(field, value)`, `Uncheck(field, value)`, `Radio(field, value)` | Set checkboxes and radio buttons. |
| `Attach(field, paths)` | Choose files. |

<a name="mouse-and-keyboard"></a>

### Mouse and Keyboard

`Click`, `DoubleClick`, `RightClick`, `MouseOver`, `ScrollTo`, `Drag(from, to)`, and `Keys("@search", "Control+A", "Delete")`.

<a name="dialogs"></a>

### Dialogs

Say what to answer **before** the step that opens the dialog. Dialogs are dismissed otherwise.

```csharp
browser.AcceptDialog().Press("Delete").AssertDialogOpened("Delete this post?");
```

`AcceptDialog("text")` also answers a `prompt`.

<a name="parts-of-a-page-and-frames"></a>

### Parts of a Page and Frames

```csharp
browser.Within("@comments", part => part.Press("Reply").AssertSee("Your reply"));
browser.WithinFrame("iframe.payment", frame => frame.Type("card", "4242"));
```

<a name="logging-in"></a>

### Logging In

`LoginAs(user)` logs in a saved user without the form, `LoginAs(user, "admin")` with another [guard](authentication.md). `Logout()` deletes all cookies. Both leave the current page, so follow them with `Visit`.

<a name="reading-values-and-scripts"></a>

### Reading Values and Scripts

`Text(selector)`, `Value(field)`, `Attribute(selector, name)`, `Count(selector)`, and `Path()` return a task with the value. `Script(javascript)` runs a script, and `await browser.Script<int>("1 + 2")` returns its result. `Cookie(name, value)` and `DeleteCookie(name)` change cookies.

`browser.Page` is Playwright's own page, for everything else.

<a name="several-browsers"></a>

### Several Browsers

```csharp
await app.Browse(async (first, second) =>
{
    await first.LoginAs(ann).Visit("/chat");
    await second.LoginAs(bob).Visit("/chat").Type("message", "Hi Ann").Press("Send");
    await first.AssertSee("Hi Ann");
});
```

<a name="waiting"></a>

## Waiting

Steps wait until their element can be used, and assertions until they are true, for up to 5 seconds. `WithTimeout(TimeSpan)` changes that. You rarely need more, but there are `WaitFor(selector)`, `WaitUntilMissing(selector)`, `WaitForText(text)`, `WaitForPath(path)`, and `WaitUntil(javascript)`, each with an optional number of seconds, and `Pause(milliseconds)`.

An assertion that something is absent, such as `AssertDontSee`, is true at once when the page has not changed yet. First assert something that shows the change has happened.

<a name="assertions"></a>

## Assertions

| Area | Assertions |
|---|---|
| Page | `AssertTitle`, `AssertTitleContains`, `AssertPathIs` (`*` stands for anything), `AssertPathIsNot`, `AssertPathBeginsWith`, `AssertRouteIs`, `AssertQueryStringHas`, `AssertQueryStringMissing`, `AssertFragmentIs` |
| Text | `AssertSee`, `AssertDontSee`, `AssertSeeIn`, `AssertDontSeeIn`, `AssertSeeNothingIn`, `AssertSeeLink`, `AssertDontSeeLink`, `AssertSourceHas`, `AssertSourceMissing` |
| Elements | `AssertVisible`, `AssertMissing` (hidden or absent), `AssertPresent`, `AssertNotPresent`, `AssertCount`, `AssertAttribute`, `AssertAttributeContains`, `AssertAttributeMissing`, `AssertAriaAttribute`, `AssertDataAttribute` |
| Forms | `AssertInputValue`, `AssertInputValueIsNot`, `AssertChecked`, `AssertNotChecked`, `AssertRadioSelected`, `AssertRadioNotSelected`, `AssertSelected`, `AssertNotSelected`, `AssertSelectHasOptions`, `AssertSelectMissingOption`, `AssertEnabled`, `AssertDisabled`, `AssertButtonEnabled`, `AssertButtonDisabled`, `AssertFocused` |
| Login and cookies | `AssertAuthenticated`, `AssertAuthenticatedAs`, `AssertGuest`, `AssertHasCookie`, `AssertCookieMissing`, `AssertCookieValue` |
| Scripts | `AssertScript(javascript, value)`, `AssertNoJavaScriptErrors`, `AssertDialogOpened` |

<a name="pages"></a>

## Pages

A page object keeps an address and short names for selectors in one place:

```csharp
public sealed class LoginPage : Page
{
    public override string Url => "/login";
    public override Browser Assert(Browser browser) => base.Assert(browser).AssertSee("Log in");
    public override Dictionary<string, string> Elements => new() { ["@email"] = "input[name=Email]" };
}
```

`browser.Visit(new LoginPage()).Type("@email", "ann@example.com")` opens it, runs `Assert`, and knows its names. `On(new LoginPage())` does the same after a click brought you there.

<a name="components"></a>

## Components

A component is a part that several pages share. Its selectors only look inside its root element:

```csharp
public sealed class DatePicker : Component
{
    public override string Selector => ".date-picker";
    public override Dictionary<string, string> Elements => new() { ["@next"] = "button.next" };
}

browser.Within(new DatePicker(), picker => picker.Click("@next").AssertSee("May"));
```

<a name="failures"></a>

## Failures

A failed test saves a screenshot, the page source, and the browser's console, and names the files in its message. `Screenshot(name)`, `StoreSource(name)`, and `StoreConsoleLog(name)` save them at any step. Set `DUSK_HEADFUL=1` to watch the browser.

<a name="continuous-integration"></a>

## Continuous Integration

GitHub's Ubuntu runners have what Chromium needs, so `dotnet test` is enough. On other Linux machines, the system libraries may be missing; `npx playwright install-deps chromium` installs them.

<a name="complete-example"></a>

## Complete Example: Logging In

In the [Blog test project](examples.md#automated-http-tests), with `DotBlaze.Dusk` added and login pages from `dotblaze make:auth`:

```csharp
// Blog.Tests/LoginTest.cs
using Blog.Models;
using DotBlaze;
using DotBlaze.Dusk;
using Xunit;

namespace Blog.Tests;

public class LoginTest(DuskApp<Program> app) : IClassFixture<DuskApp<Program>>
{
    [Fact]
    public async Task Users_log_in_with_their_password()
    {
        await app.RefreshDatabase();
        var user = await app.Run(() => User.Factory().Create(new { Email = "ann@example.com", Password = Hash.Make("password123") }));

        await app.Browse(browser => browser
            .Visit("/login")
            .Type("Email", "ann@example.com").Type("Password", "wrong-password").Press("Log in")
            .AssertPathIs("/login").AssertGuest()
            .Type("Password", "password123").Press("Log in")
            .AssertPathIsNot("/login").AssertAuthenticatedAs(user).AssertNoJavaScriptErrors());
    }
}
```

Run `dotnet test Blog.Tests --filter FullyQualifiedName~LoginTest`. DotBlaze's own [Dusk tests](../tests/DotBlaze.Dusk.Tests/DuskTest.cs) use every assertion.
