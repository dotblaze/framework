# URL Properties

`[Url]` synchronizes a supported public state property with a query-string parameter. This makes filters and pagination linkable without introducing session persistence.

- [Bind Query Parameters](#bind-query-parameters)
- [Defaults and Browser History](#defaults-and-browser-history)
- [Types and Limits](#types-and-limits)
- [Related Documentation](#related-documentation)

<a name="bind-query-parameters"></a>
## Bind Query Parameters

```csharp
public class SearchPage : LiveComponent
{
    [Url("q", History = true)] public string Search { get; set; } = "";
    [Url("page", History = true)] public int Page { get; set; } = 1;

    public void UpdatedSearch() => Page = 1;
    public void Next() => Page = checked(Page + 1);
}
```

```html
@model SearchPage
<section>
    <input type="search" live:model.live.debounce.300ms="Search" />
    <p>Page {{ Model.Page }}</p>
    <button type="button" live:click="Next">Next page</button>
</section>
```

`?q=hello&page=2` supplies initial values before `Mount()`. Without a name argument, the property name is the query key. Browser query values are untrusted: validate or normalize page ranges and filter values before using them in queries.

<a name="defaults-and-browser-history"></a>
## Defaults and Browser History

The default is captured before the initial query value is applied. Values equal to that default are omitted from the URL. Unrelated query parameters and the fragment are preserved.

Without `History = true`, updates replace the current history entry. Enabling history pushes changed URL state; Back/Forward restore URL-bound properties and rerender the component. Pending plain `live:model` edits do not update the URL until a request is accepted.

Initial query assignment is not a browser property-update request: do not depend on `UpdatedSearch()` to normalize the initial query. Handle initial constraints in `Mount()` or the operation using the values.

<a name="types-and-limits"></a>
## Types and Limits

Supported types are strings, booleans, and numbers, including nullable variants. Collections, arbitrary DTOs, and enums are not supported URL properties. Locked and reactive properties cannot be URL-bound. Duplicate query names within one component fail validation; choose unique names across all components on the page too.

The available attribute options are the optional name and `History`. There are no documented `Except`, `Keep`, or custom codec options. URL state is public and may appear in browser history, logs, and shared links: never bind passwords or tokens. Conversion is not business validation; malformed query values can fail initial rendering rather than becoming a form error.

<a name="related-documentation"></a>
## Related Documentation

[URL state](live.md#url-state) · [Data binding](live.md#data-binding) · [Validation](live.md#forms-and-validation) · [Navigation](live.md#navigation)

## SampleApp screenshot

SampleApp search results with query-string state. This illustrates the rendered component, not every snippet on this page.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/live/search-dark.png">
  <img src="images/live/search.png" width="720" alt="SampleApp search results with query-string state">
</picture>
