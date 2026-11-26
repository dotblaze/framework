# Database: Pagination

- [Introduction](#introduction)
- [Basic Usage](#basic-usage)
    - [Paginating Model Queries](#paginating-model-queries)
    - [Choosing the Page Manually](#choosing-the-page-manually)
- [Displaying Pagination Results](#displaying-pagination-results)
    - [Generating Page Links](#generating-page-links)
    - [Converting Results to JSON](#converting-results-to-json)
- [Paginator Reference](#paginator-reference)
- [Not Yet Available](#not-yet-available)

<a name="introduction"></a>

## Introduction

Model queries can be paginated with a single call. Like Laravel's `paginate()`, DotBlaze reads the current page from the `page` query string parameter, counts the total number of rows, and fetches only the rows for that page.

<a name="basic-usage"></a>

## Basic Usage

<a name="paginating-model-queries"></a>

### Paginating Model Queries

Call `Paginate` on a model or at the end of any model query. The argument is the number of items per page (15 by default):

```csharp
public async Task<IActionResult> Index() =>
    View(await Post.Scope(Post.Latest).With(p => p.User).Paginate(10));
```

`Paginate` runs two queries: a `COUNT` for the total and a `Skip`/`Take` query for the page. Give the query an order (here the `Latest` scope sorts by id) so pages are stable.

A page number below 1 is treated as 1. A page past the end returns an empty `Items` collection.

<a name="choosing-the-page-manually"></a>

### Choosing the Page Manually

Outside an HTTP request there is no query string, so the page defaults to 1. Pass `page` explicitly when you need a specific page:

```csharp
var page = await Book.OrderByDesc(b => b.Price).Paginate(perPage: 2, page: 2);

page.Total;        // 5
page.LastPage;     // 3
page.HasMorePages; // true
```

<a name="displaying-pagination-results"></a>

## Displaying Pagination Results

`Paginate` returns a `Paginator<T>`. Its `Items` property is a [collection](collections.md) of the models on the current page:

```html
@model Paginator<Post>

@foreach (var post in Model.Items)
{
    <article>
        <a href="@Route("posts.show", new { post = post.Id })">@post.Title</a>
        <p>by @post.User?.Name</p>
    </article>
}

@if (Model.Items.IsEmpty())
{
    <p>No posts yet.</p>
}
```

<a name="generating-page-links"></a>

### Generating Page Links

DotBlaze does not render pagination markup for you. Build the links with `Url(page)`, which returns the current path with `page` set and the rest of the query string kept (so filters such as `?search=dotblaze` survive):

```html
<div class="mt-6 flex justify-between text-sm">
    @if (!Model.OnFirstPage) { <a href="@Model.Url(Model.CurrentPage - 1)">&larr; Newer</a> } else { <span></span> }
    @if (Model.HasMorePages) { <a href="@Model.Url(Model.CurrentPage + 1)">Older &rarr;</a> }
</div>
```

Outside a request, `Url(3)` returns just `?page=3`.

<a name="converting-results-to-json"></a>

### Converting Results to JSON

A `Paginator<T>` returned from a controller is serialized like any other object, and the models in `Items` follow the [model serialization](models-serialization.md) rules (`[Hidden]`, `[Appends]`, ...):

```csharp
public async Task<IActionResult> Index() => Json(await Post.Paginate());
```

```json
{
  "items": [ { "id": 1, "title": "Sample post 1", "excerpt": "..." } ],
  "total": 12,
  "perPage": 15,
  "currentPage": 1,
  "lastPage": 1,
  "hasMorePages": false,
  "onFirstPage": true
}
```

<a name="paginator-reference"></a>

## Paginator Reference

| Member | Description |
|---|---|
| `Items` | `Collection<T>` of the models on this page. |
| `Total` | Total number of matching rows. |
| `PerPage` | Items per page. |
| `CurrentPage` | The current page number. |
| `LastPage` | Number of the last page (at least 1). |
| `HasMorePages` | `true` if there is a page after this one. |
| `OnFirstPage` | `true` on page 1. |
| `Url(int page)` | URL for the given page, keeping the current query string. |

<a name="not-yet-available"></a>

## Not Yet Available

There is no `simplePaginate`, cursor pagination, built-in link views, or pagination for `DB.Table` queries. Use `Skip` and `Take` on a model query when you need something else.
