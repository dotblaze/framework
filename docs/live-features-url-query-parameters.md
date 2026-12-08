# URL Query Parameters

Keep selected public state in the query string so users can bookmark or share a view. Never put secrets in URL state.

- [Usage](#usage)

<a name="usage"></a>

## Usage

Mark string, boolean, or numeric properties (including nullable ones) with `[Url]` to initialize them from the query string and keep the URL in sync after updates:

```csharp
[Url("search", History = true)] public string Search { get; set; } = "";
[Url("page", History = true)] public int Page { get; set; } = 1;
```

`?search=hello&page=2` loads those values before `Mount()`. The name defaults to the property name; give each URL-bound property on the page a unique query name. Values equal to their initial defaults are omitted. Other query parameters and the URL fragment are preserved.

By default changes replace the current history entry. `History = true` pushes an entry, so Back/Forward restore the component's properties and re-render it. Locked and reactive properties cannot be URL-bound.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)

## SampleApp screenshot

SampleApp search results with query-string state. This illustrates the rendered component, not every snippet on this page.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/live/search-dark.png">
  <img src="images/live/search.png" width="720" alt="SampleApp search results with query-string state">
</picture>
