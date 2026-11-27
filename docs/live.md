# Live Components

- [Introduction](#introduction)
- [Installation](#installation)
- [Creating Components](#creating-components)
    - [Rendering Components](#rendering-components)
    - [Passing Parameters](#passing-parameters)
- [Properties](#properties)
    - [Locked Properties](#locked-properties)
    - [Computed Values](#computed-values)
- [Actions](#actions)
    - [Calling Actions](#calling-actions)
    - [Magic Actions](#magic-actions)
    - [Security](#action-security)
    - [Persistent Middleware](#persistent-middleware)
- [Data Binding (`live:model`)](#data-binding)
- [Forms and Validation](#forms-and-validation)
    - [Real-Time Validation](#real-time-validation)
    - [Without JavaScript](#without-javascript)
- [File Uploads](#file-uploads)
- [Lifecycle Hooks](#lifecycle-hooks)
- [Events](#events)
- [Loading States](#loading-states)
- [Polling](#polling)
- [Lazy Loading](#lazy-loading)
- [Nesting Components](#nesting-components)
- [Redirecting and Flash Data](#redirecting)
- [Alpine.js](#alpine)
- [JavaScript API](#javascript-api)
- [How It Works](#how-it-works)
- [Testing](#testing)

<a name="introduction"></a>

## Introduction

Live components are DotBlaze's version of [Livewire](https://livewire.laravel.com): interactive components written in C# and Razor, without writing JavaScript. A component is a class whose public properties are its state and whose public methods are actions; its view renders that state. When the user clicks a button or types in a bound field, the browser sends the state and the action to the server, the server runs it and renders the view again, and the page is patched in place.

```csharp
public class Counter : LiveComponent
{
    public int Count { get; set; }

    public void Increment() => Count++;
}
```

```html
@model Counter
<div>
    <span>@Model.Count</span>
    <button type="button" live:click="Increment">+</button>
</div>
```

Everything travels over plain HTTP requests (no WebSocket, no server-side session per component): the state lives in a signed snapshot in the page.

<a name="installation"></a>

## Installation

Live components are part of the `DotBlaze` package. Add the script to your layout's `<head>`, before Alpine:

```html
<head>
    ...
    @Live.Scripts()
    <script defer src="~/build/alpine.js" asp-append-version="true"></script>
</head>
```

`@Live.Scripts()` outputs a CSRF token, a small style rule, and `/_live/live.js` (DotBlaze's client together with [morphdom](https://github.com/patrick-steele-idem/morphdom)), served by the framework; there is nothing to install with npm. The application template's layout already includes it.

<a name="creating-components"></a>

## Creating Components

```shell
dotblaze make:live Counter
```

This creates `app/Live/Counter.cs` (namespace `YourApp.LiveComponents`) and a [Blade view](blade.md), `resources/views/live/counter.blade.html`, and adds the namespace to `_ViewImports.cshtml`. A component's **name** is its class name in kebab case (`PostSearch` → `post-search`), and its view is `resources/views/live/{name}.blade.html` (or `{name}.cshtml` for a Razor view) with the component as `@model`. Override `View` to use another view. Component classes must have unique names in the application.

> [!NOTE]
> The namespace is `LiveComponents`, not `Live`: a namespace called `Live` would hide the `Live` facade.

The view must have **one root element**; DotBlaze adds its attributes to it.

<a name="rendering-components"></a>

## Rendering Components

```html
<live:counter />
<live:counter step="2" key="first" />
<live:post-stats lazy />
```

The tag's name is the component's name (its class name in kebab case); its attributes set public properties before `Mount()` (`step` sets `Step`, `step-size` sets `StepSize`), except `key` and `lazy`. The tags need the [component tag helper](views.md#enabling-components) (`@addTagHelper *, DotBlaze`, in the template's `_ViewImports.cshtml`). Attribute values are strings, converted to the property's type. To pass objects, use the C# form:

```html
@(await Live.Render<Counter>())
@(await Live.Render("counter"))
```

Generic calls in Razor markup need the parentheses (see [views](views.md#razor-syntax-for-generic-calls)).

<a name="passing-parameters"></a>

### Passing Parameters

Parameters set public properties before `Mount()`:

```html
@(await Live.Render<Counter>(new { Count = 10, Step = 2 }))
```

<a name="properties"></a>

## Properties

Public properties with a public getter **and setter** are the component's state. They are serialized to JSON after every request and restored before the next one, so their types must be JSON-serializable. [Models](models.md) are stored by their key and fetched again on every request, like in queued jobs.

<a name="locked-properties"></a>

### Locked Properties

The browser can change any public property (that is what `live:model` does). Mark properties it must not change with `[Locked]`; an update to one is refused with `403`. Properties holding models (or lists of models) are always locked, so the browser cannot swap a model id:

```csharp
[Locked] public long PostId { get; set; }
public Post Post { get; set; } = null!;   // locked automatically
```

<a name="computed-values"></a>

### Computed Values

Values that should not be part of the state, such as query results, go in properties without a public setter, filled in `Rendering()`. From the sample's `PostSearch`:

```csharp
public string Search { get; set; } = "";
public int Page { get; set; } = 1;

public Paginator<Post> Results { get; private set; } = null!;

public override async Task Rendering()
{
    var term = Search.Trim();
    Results = await Post.Scope(Post.Latest)
        .Where(p => term == "" || p.Title.Contains(term) || p.Body.Contains(term))
        .With(p => p.User)
        .Paginate(10, Page);
}
```

<a name="actions"></a>

## Actions

<a name="calling-actions"></a>

### Calling Actions

Public methods are actions. They may be `async` and take parameters:

```csharp
public void GoToPage(int page) => Page = Math.Max(1, page);

public async Task Delete(long id)
{
    var post = await Post.FindOrFail(id);
    await Gate.Authorize("delete", post);
    await post.Delete();
}
```

```html
<button type="button" live:click="GoToPage(@(Model.Page + 1))">Older</button>
<button type="button" live:click="Delete(@post.Id)">Delete</button>
<form live:submit="Save">...</form>
<input live:keydown.enter="Search" />
```

| Directive | Fires on |
|---|---|
| `live:click` | click (`.prevent`, `.stop`, `.self` modifiers) |
| `live:dblclick` | double click |
| `live:submit` | form submit (the default submit is always prevented; the form's buttons are disabled until the response) |
| `live:keydown` | key press; `.enter`, `.escape`, `.tab`, `.space`, arrows, or a key name |

Arguments are JavaScript expressions evaluated in the browser (`$event` is the DOM event) and converted to the parameter types on the server.

<a name="magic-actions"></a>

### Magic Actions

| Action | Effect |
|---|---|
| `$refresh` | Re-render without calling anything. |
| `$set('Name', value)` | Set a property and re-render. |
| `$toggle('Name')` | Flip a boolean property. |
| `$dispatch('event', data)` | Dispatch an [event](#events) from the browser. |

<a name="action-security"></a>

### Security

Treat every action like a controller action: anyone can call it with any arguments. Authorize inside the action (`Gate.Authorize`, see [authorization](authorization.md)); an `AuthorizationException` answers `403`, a missing model `404`. Only public methods declared on your component are callable: lifecycle hooks, `Updating*`/`Updated*` hooks, and the base class's members (`Redirect`, `Dispatch`, ...) are not. Each request must carry the CSRF token, and a snapshot that was changed in the browser is refused with `403`.

<a name="persistent-middleware"></a>

### Persistent Middleware

Updates are sent to `/_live/update`, not to the page's route, yet they still pass the page's checks: when a component is rendered, the route's [middleware](middleware.md) (with its [parameters](middleware.md#middleware-parameters)) and its passed [`.Can(...)`](authorization.md#via-middleware) checks are stored in the signed snapshot, and every update runs them again before the component is restored. Like Livewire's persistent middleware, but every alias is persistent by default.

```csharp
Route.Get<ReportController>("/reports", c => c.Index).Middleware("auth", "verified", "role:admin");
Route.Get<PostController>("/posts/{post}/edit", c => c.Edit).Can("update", "post");
```

A component on these pages stops working as soon as the user's email is no longer verified, the `admin` role is taken away, or the post's policy no longer allows `update`:

- The middleware runs as if the page itself were requested again: a `GET` of the page's path, with its query string and route values, asking for HTML. A middleware that **redirects** (as `verified` does, or `auth` for a guest) makes the browser go there, the same as [`Redirect`](#redirecting) from an action.
- Any other refusal (a `403` from `role`) is answered with that status, and the browser fires a `live:error` event; the component keeps its state.
- `.Can` checks fetch their models again by key and ask the [Gate](authorization.md) again; a refusal answers `403`.

`guest`, `signed` (a signed link may already have expired), `csrf` (updates check the token themselves), and `trim-strings` are not run again. `throttle` is, so live updates count toward the page's limit. To skip another middleware, for example one that counts requests, call this in a provider's `Boot` method:

```csharp
Live.SkipPersistentMiddleware("throttle");
```

Components rendered during an update (new children) keep the checks of the page they are on. A component rendered outside a route (in a mail view, for example) has nothing to check. A logged-out user does not reach these checks at all: the CSRF token belongs to the login, so the update is refused with `419` and the browser offers to reload the page.

> [!NOTE]
> These checks guard the page, not each action. Keep authorizing actions that change data (`Gate.Authorize`), since an action may need more than the page did.

<a name="data-binding"></a>

## Data Binding (`live:model`)

`live:model` binds an input to a property. The input's value is set from the state after every render.

```html
<input type="text" live:model="Title" />                      <!-- sent with the next action -->
<input type="search" live:model.live="Search" />              <!-- sent while typing (150 ms debounce) -->
<input type="search" live:model.live.debounce.300ms="Search" />
<input type="text" live:model.blur="Title" />                 <!-- sent when the field loses focus -->
<select live:model.change="Sort">...</select>                 <!-- sent on change -->
<input type="checkbox" live:model="Published" />              <!-- bool -->
```

Like Livewire 3, plain `live:model` is deferred: the value is kept in the browser and sent with the next action, so typing costs no requests. Numbers typed into inputs arrive as strings and are converted to the property type; a value that cannot be converted adds a validation error to that property instead of failing the request.

<a name="forms-and-validation"></a>

## Forms and Validation

Derive from `LiveComponent<TSelf>` to get FluentValidation rules, written like a [form request](validation.md#creating-form-requests):

```csharp
public class PostForm : LiveComponent<PostForm>
{
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";

    public override void Rules(RuleSet<PostForm> r)
    {
        r.Field(x => x.Title).NotEmpty().MaximumLength(255);
        r.Field(x => x.Body).NotEmpty();
    }

    public async Task Save()
    {
        await Validate();   // invalid → errors are shown and Save stops here
        ...
    }
}
```

`Validate()` stops the action with the errors when the data is invalid; the component is rendered with them. In the view:

```html
<input type="text" live:model.blur="Title" />
@if (Model.Error("Title") is string error) { <span class="text-red-600">@error</span> }
```

`Error(field)`, `HasError(field)`, `HasErrors()`, `Errors`, `AddError(field, message)`, and `ResetErrors(fields...)` manage the error bag, which is kept between requests.

<a name="real-time-validation"></a>

### Real-Time Validation

Validate one field when it changes with an `Updated{Property}` hook and `ValidateOnly`:

```csharp
public Task UpdatedTitle() => ValidateOnly(nameof(Title));
```

<a name="without-javascript"></a>

### Without JavaScript

A live form can also be an ordinary form: give the inputs `name` attributes, an `action`, and `@Csrf()`. With JavaScript, `live:submit` takes over; without it, the browser posts to your controller. The sample's `post-form.cshtml` does this, showing `Model.Error(...) ?? Error(...)` so both the component's errors and [flashed validation errors](validation.md) appear.

<a name="file-uploads"></a>

## File Uploads

Bind a file input to a `LiveFile` property (`List<LiveFile>` for `multiple`):

```csharp
public LiveFile? Cover { get; set; }

public override void Rules(RuleSet<PostForm> r) =>
    r.Field(x => x.Cover)
        .Must(f => f is null || f.IsImage).WithMessage("The cover must be an image.")
        .Must(f => f is null || f.Size <= 2 * 1024 * 1024).WithMessage("The cover may not be larger than 2 MB.");

public Task UpdatedCover() => ValidateOnly(nameof(Cover));

public async Task Save()
{
    await Validate();
    if (Cover is not null) post.CoverPath = await Cover.Store("covers", "public");
}
```

```html
<input type="file" accept="image/*" live:model="Cover" />
<span live:loading live:target="Cover">Uploading…</span>
```

When a file is chosen it is uploaded at once to `/_live/upload` and kept in `storage/app/live-tmp`; the property holds a signed, expiring reference (24 hours) to it. `Name`, `Size`, `ContentType`, `Extension`, `IsImage`, and `OpenRead()` describe it; `Store(directory, disk)` and `StoreAs(directory, name, disk)` move it to a [disk](filesystem.md). The browser's file name is not trusted: `Store` keeps only a short alphanumeric extension. Uploads larger than `live.upload_max_kb` (default 12288) are refused with `413`, and the browser fires a `live:upload-error` window event. An upload carries its component's signed snapshot, and passes the page's [persistent middleware](#persistent-middleware) like any update; an upload without one is refused.

<a name="lifecycle-hooks"></a>

## Lifecycle Hooks

| Hook | Runs |
|---|---|
| `Boot()` | At the start of every request, including the first render. |
| `Mount()` | Once, on the first render, after the parameters are set. |
| `Hydrate()` | At the start of every later request, after the state is restored. |
| `Updating(property, value)` / `Updating{Property}(value)` | Before a property is changed from the browser. |
| `Updated(property)` / `Updated{Property}()` | After it is changed. |
| `Rendering()` | Before every render. |
| `Dehydrate()` | At the end of every request, before the state is saved. |

All hooks may be `async`. `Updated{Property}` and `Updating{Property}` are found by name and may take the new value as a parameter.

<a name="events"></a>

## Events

`Dispatch(name, data)` sends an event to every component on the page that listens to it with `[On(name)]`, and fires a window event with that name (listen with Alpine's `x-on:name.window`). From the sample, marking notifications as read refreshes the bell in the navigation:

```csharp
public class NotificationList : LiveComponent
{
    public async Task MarkAllRead()
    {
        await Auth.User<User>()!.MarkNotificationsAsRead();
        Dispatch("notifications-read");
    }
}

public class NotificationBell : LiveComponent
{
    [On("notifications-read")]
    [On("notification-received")]
    public void Refresh() { }
}
```

A listener method may take the event data as a parameter. `DispatchTo<T>(name, data)` reaches only components of type `T`; `DispatchSelf(name, data)` only this one. From JavaScript, `Live.dispatch("notification-received", data)` does the same; the sample's layout calls it when a [broadcast notification](notifications.md#broadcast-notifications) arrives.

<a name="loading-states"></a>

## Loading States

Elements with `live:loading` are hidden and shown only while the component is waiting for the server:

```html
<span live:loading>Saving…</span>
<span live:loading.remove>Save</span>                        <!-- hidden while loading -->
<div live:loading.class="opacity-50">...</div>
<div live:loading.class.remove="bg-white">...</div>
<button live:loading.attr="disabled">Save</button>
<span live:loading.flex>...</span>                           <!-- shown as display: flex -->
<span live:loading live:target="Save,Cover">...</span>       <!-- only for these actions or properties -->
```

<a name="polling"></a>

## Polling

```html
<div live:poll>...</div>                       <!-- $refresh every 2 seconds -->
<div live:poll.15s>...</div>
<div live:poll.5s="CheckStatus">...</div>     <!-- call an action -->
<div live:poll.10s.keep-alive>...</div>       <!-- also while the tab is in the background -->
```

Polling pauses while the browser tab is hidden. The sample's notification bell polls every 15 seconds.

<a name="lazy-loading"></a>

## Lazy Loading

A slow component can render a placeholder first and load right after the page:

```html
@(await Live.Render<PostStats>(lazy: true))
```

```csharp
public class PostStats : LiveComponent
{
    public int Posts { get; set; }

    public override async Task Mount() => Posts = await Post.Query().Count();

    public override string Placeholder() => "<p>Loading stats…</p>";
}
```

`Mount()` runs in the follow-up request, not during the page render. The placeholder must have one root element.

<a name="nesting-components"></a>

## Nesting Components

A component's view can render other components. When the parent re-renders, children that are already on the page keep their state: the server sends a placeholder for them, and the browser leaves them alone. Children are matched by `key`, by default their position; give a key when the list can change order:

```html
@for (var i = 1; i <= Model.Counters; i++)
{
    @(await Live.Render<Counter>(new { Step = i }, key: "counter-" + i))
}
```

Parameters reach a child only when it is first rendered; later changes in the parent do not update it (dispatch an event instead).

<a name="redirecting"></a>

## Redirecting and Flash Data

```csharp
Flash("status", "Post created.");
RedirectRoute("posts.show", new { post = post.Id });   // or Redirect("/posts")
```

The browser navigates after the response. `Flash` stores [flash data](responses.md#flash-data) for the next page. `SkipRender()` updates the state without sending new HTML.

<a name="alpine"></a>

## Alpine.js

Alpine works inside components. `$live` reads and changes the component from Alpine:

```html
<div x-data>
    <span x-text="$live.Count"></span>
    <button x-on:click="$live.Increment()">+</button>
    <button x-on:click="$live.Count = 0; $live.$commit()">Reset</button>
</div>
```

Reading a property returns its value, assigning sets it for the next request (like `live:model`), and any other name calls that action. `$live.$refresh()` and `$live.$commit()` send a request. To confirm before an action, stop the click in Alpine:

```html
<button live:click="Delete(@post.Id)" x-data x-on:click="if (!confirm('Delete this post?')) $event.stopImmediatePropagation()">Delete</button>
```

<a name="javascript-api"></a>

## JavaScript API

| | |
|---|---|
| `Live.dispatch(name, data, to)` | Dispatch an event to listening components (and as a window event). |
| `Live.find(id)`, `Live.all()` | Component objects (`data`, `memo`, `commit(calls)`). |
| `live:error` window event | A request failed (`detail.status`, `detail.body`). |
| `live:upload-error` window event | An upload was refused (`detail.message`). |

<a name="how-it-works"></a>

## How It Works

1. The first render runs `Boot` and `Mount`, renders the view, and adds `live:id`, `live:snapshot` (the state and some bookkeeping as JSON), and `live:checksum` (a signature made with the app's [Data Protection keys](encryption.md)) to the root element.
2. An action sends the snapshot, the checksum, the changed properties, and the calls to `POST /_live/update`, with the CSRF token in the `RequestVerificationToken` header.
3. The server checks the signature, restores the component (models are fetched again), applies the updates with their hooks, runs the actions, renders the view, and returns the HTML, a new snapshot, and the effects (events, redirect).
4. live.js patches the DOM with morphdom, keeping the focused input and child components, and fires the events.

A request runs through the normal pipeline, so `Auth`, the database, and every facade work in components. Requests of one component are sent one at a time, in order. Because the signature uses the Data Protection keys, every server must share them (see [deployment](deployment.md)).

<a name="testing"></a>

## Testing

`DotBlaze.Testing` drives a component over HTTP the way live.js does, like Livewire's `Livewire::test`: it reads the component's snapshot from a page, sends updates and calls to `/_live/update`, and checks the returned state, HTML, errors, and effects:

```csharp
var counter = await app.Client().Live("/", "counter");
await counter.Call("Increment");
counter.AssertSet("Count", 1).AssertSee("1");

var form = await app.Client().ActingAs(user).Live("/posts/create", "post-form");
await form.Set(new { Title = "" });
form.AssertHasErrors("Title");
```

See [Testing Live Components](http-tests.md#testing-live-components) for every method. To test the JavaScript side too, run the app in a real browser; `tests/Browser/live.e2e.js` does that for the sample with Playwright (job `browser` in CI).
