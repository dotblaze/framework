# Computed Values

**There is no `[Computed]` attribute.** DotBlaze provides the protected `Computed()` helper for request-local memoization inside a getter. This avoids repeating a calculation or query while one component request renders.

- [Define a Computed Getter](#define-a-computed-getter)
- [Invalidate a Cached Value](#invalidate-a-cached-value)
- [Async Values and Limits](#async-values-and-limits)
- [Related Documentation](#related-documentation)

<a name="define-a-computed-getter"></a>
## Define a Computed Getter

```csharp
public class LineTotal : LiveComponent
{
    public int Quantity { get; set; } = 1;
    public decimal UnitPrice { get; set; } = 25m;
    public decimal Total => Computed(() => Quantity * UnitPrice);
}
```

```html
@model LineTotal
<div>
    <input type="number" min="1" live:model.live="Quantity" />
    <p>Total: {{ Model.Total }}</p>
</div>
```

The calling member's name is the default cache key. The first read evaluates the factory; later reads reuse its result, including `null`. A getter without a public setter is not snapshot state. Render it on the server: `live:text="Total"` cannot access this server-only getter.

The price here is editable demo state, not an authoritative checkout price. Calculate real prices from authorized server data.

<a name="invalidate-a-cached-value"></a>
## Invalidate a Cached Value

Dependencies are not tracked. Invalidate if a dependency changes after the value may already have been read during the same request:

```csharp
public void UpdatedQuantity() => ForgetComputed(nameof(Total));
public void UpdatedUnitPrice() => ForgetComputed(nameof(Total));

public void AddOne()
{
    Quantity++;
    ForgetComputed(nameof(Total));
}
```

`ForgetComputed("Total", "Other")` clears named entries; `ForgetComputed()` clears all. Direct server assignments do not invoke browser-update hooks, so invalidate in the action too when needed. An explicit `key: "custom-key"` is supported; never share a key between unrelated computations or result types.

<a name="async-values-and-limits"></a>
## Async Values and Limits

```csharp
public Task<int> PostCount => Computed(() => Post.Query().Count());
```

```html
<p>Posts: {{ await Model.PostCount }}</p>
```

Async getters cache their `Task`, sharing the work across reads. Failed or canceled tasks are retried on the next computed read. Use `Task<T>`, not a potentially single-consumption `ValueTask<T>`.

Each restored component instance gets a fresh cache. This is not cross-request caching, shared caching, or an attribute that intercepts arbitrary getters. Re-authorize queries as required; memoization adds no access control. For data needed only before rendering, a private-set property populated in `Rendering()` is another supported option.

<a name="related-documentation"></a>
## Related Documentation

[Computed values](live.md#computed-values) · [Properties](live.md#properties) · [Lifecycle hooks](live.md#lifecycle-hooks)
