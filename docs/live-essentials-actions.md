# Actions

Call C# methods from DOM events. DotBlaze uses `live:` directives; `wire:` is not a supported alias.

- [Calling actions](#calling-actions)
- [Magic actions](#magic-actions)
- [Authorization](#authorization)
- [Persistent middleware](#persistent-middleware)

<a name="calling-actions"></a>

## Calling actions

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
<button type="button" live:click="GoToPage({{ Model.Page + 1 }})">Older</button>
<button type="button" live:click="Delete({{ post.Id }})">Delete</button>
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

## Magic actions

| Action | Effect |
|---|---|
| `$refresh` | Re-render without calling anything. |
| `$set('Name', value)` | Set a property and re-render. |
| `$toggle('Name')` | Flip a boolean property. |
| `$dispatch('event', data)` | Dispatch an [event](live.md#events) from the browser. |

<a name="authorization"></a>

## Authorization

Treat every action like a controller action: anyone can call it with any arguments. Authorize inside the action (`Gate.Authorize`, see [authorization](authorization.md)); an `AuthorizationException` answers `403`, a missing model `404`. Only public methods declared on your component are callable: lifecycle hooks, `Updating*`/`Updated*` hooks, and the base class's members (`Redirect`, `Dispatch`, ...) are not. Each request must carry the CSRF token, and a snapshot that was changed in the browser is refused with `403`.

<a name="persistent-middleware"></a>

## Persistent middleware

Updates are sent to `/_live/update`, not to the page's route, yet they still pass the page's checks: when a component is rendered, the route's [middleware](middleware.md) (with its [parameters](middleware.md#middleware-parameters)) and its passed [`.Can(...)`](authorization.md#via-middleware) checks are stored in the signed snapshot, and every update runs them again before the component is restored. Like Livewire's persistent middleware, but every alias is persistent by default.

```csharp
Route.Get<ReportController>("/reports", c => c.Index).Middleware("auth", "verified", "role:admin");
Route.Get<PostController>("/posts/{post}/edit", c => c.Edit).Can("update", "post");
```

A component on these pages stops working as soon as the user's email is no longer verified, the `admin` role is taken away, or the post's policy no longer allows `update`:

- The middleware runs as if the page itself were requested again: a `GET` of the page's path, with its query string and route values, asking for HTML. A middleware that **redirects** (as `verified` does, or `auth` for a guest) makes the browser go there, the same as [`Redirect`](live.md#redirecting) from an action.
- Any other refusal (a `403` from `role`) is answered with that status, and the browser fires a `live:error` event; the component keeps its state.
- `.Can` checks fetch their models again by key and ask the [Gate](authorization.md) again; a refusal answers `403`.

`guest`, `signed` (a signed link may already have expired), `csrf` (updates check the token themselves), and `trim-strings` are not run again. `throttle` is, so live updates count toward the page's limit. To skip another middleware, for example one that counts requests, call this in a provider's `Boot` method:

```csharp
Live.SkipPersistentMiddleware("throttle");
```

Components rendered during an update (new children) keep the checks of the page they are on. A component rendered outside a route (in a mail view, for example) has nothing to check. A logged-out user does not reach these checks at all: the CSRF token belongs to the login, so the update is refused with `419` and the browser offers to reload the page.

> [!NOTE]
> These checks guard the page, not each action. Keep authorizing actions that change data (`Gate.Authorize`), since an action may need more than the page did.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)

## SampleApp screenshot

SampleApp counter after Increment. This illustrates the rendered component, not every snippet on this page.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/live/counter-dark.png">
  <img src="images/live/counter.png" width="688" alt="SampleApp counter after Increment">
</picture>
