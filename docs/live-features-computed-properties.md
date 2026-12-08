# Computed Properties

Memoize expensive values for one component request using the C# `Computed` helper. There is no `[Computed]` interception attribute.

- [Usage](#usage)

<a name="usage"></a>

## Usage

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

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
