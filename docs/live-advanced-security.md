# Security

Every public writable property, action argument, event payload and upload is an untrusted input. Client directives are user experience, not authorization.

- [Authorize every mutation](#authorize-every-mutation)
- [Lock identity, not secrets](#lock-identity-not-secrets)
- [Replay page access checks](#replay-page-access-checks)
- [Safe output and uploads](#safe-output-and-uploads)
- [A mutation pattern](#a-mutation-pattern)

<a name="authorize-every-mutation"></a>

## Authorize every mutation

Treat every action like a controller action: anyone can call it with any arguments. Authorize inside the action (`Gate.Authorize`, see [authorization](authorization.md)); an `AuthorizationException` answers `403`, a missing model `404`. Only public methods declared on your component are callable: lifecycle hooks, `Updating*`/`Updated*` hooks, and the base class's members (`Redirect`, `Dispatch`, ...) are not. Each request must carry the CSRF token, and a snapshot that was changed in the browser is refused with `403`.

<a name="lock-identity-not-secrets"></a>

## Lock identity, not secrets

The browser can change any public property (that is what `live:model` does). Mark properties it must not change with `[Locked]`; an update to one is refused with `403`. Properties holding models (or lists of models) are always locked, so the browser cannot swap a model id:

```csharp
[Locked] public long PostId { get; set; }
public Post Post { get; set; } = null!;   // locked automatically
```

<a name="replay-page-access-checks"></a>

## Replay page access checks

Updates are sent to `/_live/update`, not to the page's route, yet they still pass the page's checks. When a component is rendered, the page's path, method and route, and the route's passed [`.Can(...)`](authorization.md#via-middleware) checks, are stored in the signed snapshot. Every update matches that path against the routes again, as the router would, and runs the matched route's [middleware](middleware.md) (with its [parameters](middleware.md#middleware-parameters)) and the `.Can` checks before the component is restored. Like Livewire's persistent middleware, but every alias is persistent by default.

```csharp
Route.Get<ReportController>("/reports", c => c.Index).Middleware("auth", "verified", "role:admin");
Route.Get<PostController>("/posts/{post}/edit", c => c.Edit).Can("update", "post");
```

A component on these pages stops working as soon as the user's email is no longer verified, the `admin` role is taken away, or the post's policy no longer allows `update`:

- The middleware runs as if the page itself were requested again: a `GET` of the page's path, with its query string and route values, asking for HTML. A middleware that **redirects** (as `verified` does, or `auth` for a guest) makes the browser go there, the same as [`Redirect`](live.md#redirecting) from an action.
- Any other refusal (a `403` from `role`) is answered with that status, and the browser fires a `live:error` event; the component keeps its state.
- `.Can` checks fetch their models again by key and ask the [Gate](authorization.md) again; a refusal answers `403`.
- If the path no longer resolves to the route the component was rendered on (the route was removed, renamed or redefined, or now loses to another route), the update is refused with `404` and `{"expired": true}`, and the browser offers to reload the page. The middleware always comes from the route as it is defined now, so adding `auth` to a route also protects components on pages that were opened before the change.

`guest`, `signed` (a signed link may already have expired), `csrf` (updates check the token themselves), and `trim-strings` are not run again. `throttle` is, so live updates count toward the page's limit. To skip another middleware, for example one that counts requests, call this in a provider's `Boot` method:

```csharp
Live.SkipPersistentMiddleware("throttle");
```

Components rendered during an update (new children) keep the checks of the page they are on. A component rendered outside a route (in a mail view, for example) has nothing to check. A logged-out user does not reach these checks at all: the CSRF token belongs to the login, so the update is refused with `419` and the browser offers to reload the page.

> [!NOTE]
> These checks guard the page, not each action. Keep authorizing actions that change data (`Gate.Authorize`), since an action may need more than the page did.

<a name="safe-output-and-uploads"></a>

## Safe output and uploads

Use encoded Blade `{{ value }}` for user content. `live:text` writes `textContent`; keep expressions and attribute names developer-authored. `Stream(..., html: true)` and raw HTML rendering require trusted/sanitized markup. Validate file signatures and size before permanent storage, authorize the owning record, and avoid user-supplied paths. See [uploads](live-features-file-uploads.md).

<a name="a-mutation-pattern"></a>

## A mutation pattern

```csharp
public async Task Rename(long id)
{
    await Validate();
    var post = await Post.FindOrFail(id);
    await Gate.Authorize("update", post);
    post.Title = Title;
    await post.Save();
}
```

This fragment belongs to a `LiveComponent<TSelf>` with a writable `Title` property and title rules. Do not rely on hiding the Rename button or on a previously authorized page request. A signed old snapshot is not a lock on the database record; enforce concurrency/business invariants in the persistence operation.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
