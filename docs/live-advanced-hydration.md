# Hydration

Each update restores a new component instance from signed snapshot state. No long-lived server object is kept for a browser component.

- [Request cycle](#request-cycle)
- [What becomes public state](#what-becomes-public-state)
- [Protect record identity](#protect-record-identity)
- [Request-local derived data](#request-local-derived-data)
- [Trust boundaries](#trust-boundaries)

<a name="request-cycle"></a>

## Request cycle

1. The first render runs `Boot` and `Mount`, renders the view, and adds `live:id`, `live:snapshot` (the state and some bookkeeping as JSON), and `live:checksum` (a signature made with the app's [Data Protection keys](encryption.md)) to the root element.
2. An action sends the snapshot, the checksum, the changed properties, and the calls to `POST /_live/update`, with the CSRF token in the `RequestVerificationToken` header. Independent components committing in the same browser turn are bundled into `POST /_live/batch` (up to 50 per batch).
3. The server checks the signature, restores the component (models are fetched again), applies the updates with their hooks, runs the actions, renders the view, and returns the HTML, a new snapshot, and the effects (events, redirect, download, and buffered stream frames). Computed caches belong to this restored instance only. Actions using `Stream()` can emit NDJSON frames before the final response; each such component uses its own update request.
4. live.js patches the DOM with morphdom, keeping the focused input and child components, and fires the events.

A request runs through the normal pipeline, so `Auth`, the database, and every facade work in components. Requests of one component are sent one at a time, in order. Each entry in a batch still verifies its own signature and persistent middleware, and returns its own status; a batch is not a transaction. Because the signature uses the Data Protection keys, every server must share them (see [deployment](deployment.md)).

<a name="what-becomes-public-state"></a>

## What becomes public state

Public properties with a public getter **and setter** are the component's state. They are serialized to JSON after every request and restored before the next one, so their types must be JSON-serializable. [Models](models.md) are stored by their key and fetched again on every request, like in queued jobs.

<a name="protect-record-identity"></a>

## Protect record identity

The browser can change any public property (that is what `live:model` does). Mark properties it must not change with `[Locked]`; an update to one is refused with `403`. Properties holding models (or lists of models) are always locked, so the browser cannot swap a model id:

```csharp
[Locked] public long PostId { get; set; }
public Post Post { get; set; } = null!;   // locked automatically
```

<a name="request-local-derived-data"></a>

## Request-local derived data

Use `Computed(() => ...)` inside a getter to memoize a value **for the current component request**. The caller's member name is the default cache key. Computed values are not public writable state, so they are not sent in the snapshot or directly writable through `live:model`.

```csharp
public int Quantity { get; set; } = 1;
public decimal Price { get; set; } = 25_000;
public decimal Total => Computed(() => Quantity * Price);

public void AddItem()
{
    Quantity++;
    ForgetComputed(nameof(Total));
}
```

Repeated reads of `Total` in the same request evaluate the factory once, including when the result is `null`. A new HTTP update creates a new component instance and a fresh cache. `ForgetComputed("Total", "Other")` invalidates named entries; `ForgetComputed()` clears all entries. Invalidation is explicit: changing a dependency does not automatically invalidate a cached value. Invalidate in the action or `UpdatedQuantity()` hook when a value may already have been read during the request. You may pass `key: "custom-key"`; use a distinct key for each computation and result type.

Async computations cache their `Task`, so multiple callers share the same query:

```csharp
public Task<int> PostCount => Computed(() => Post.Query().Count());

public async Task DeletePost(long id)
{
    var post = await Post.FindOrFail(id);
    await Gate.Authorize("delete", post);
    await post.Delete();
    ForgetComputed(nameof(PostCount));
}
```

```html
<p>Posts: {{ await Model.PostCount }}</p>
```

A failed or canceled cached Task is retried on the next computed read. Use `Task<T>` for async factories, not `ValueTask<T>` (which may not support repeated consumption). This is a C# helper, **not** an attribute that intercepts arbitrary getters. It does not persist across requests or share results between users; use the normal `Cache` facade with explicitly authorized, correctly scoped keys if persistent caching is wanted.

Values that only need calculating once before a render can also use properties with a private setter, filled in `Rendering()`. From the sample's `PostSearch`:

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

<a name="trust-boundaries"></a>

## Trust boundaries

The snapshot body is JSON visible to the browser. A checksum protects integrity; it does not hide public values. `[Locked]` blocks browser writes, not reads. Private fields and private-set properties are not persisted as public state; reload server-only information in an appropriate lifecycle hook. Model identities are hydrated through the model layer, so reauthorize sensitive operations against the current record. Never handcraft checksums or accept arbitrary client type names.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
