# Pagination

Store the page number as component state and query a paginator before rendering. DotBlaze does not require a Live-specific pagination trait.

- [Component implementation](#component-implementation)
- [Render the results and controls](#render-the-results-and-controls)
- [State and authorization](#state-and-authorization)

<a name="component-implementation"></a>

## Component implementation

The sample paginates posts, resets the page when the search changes, and keeps both values in the URL:

```csharp
using SampleApp.Models;

namespace SampleApp.LiveComponents;

/// <summary>The posts list: live search, pagination, and deleting your own posts without a page load.</summary>
public class PostSearch : LiveComponent
{
    [Url("search", History = true)] public string Search { get; set; } = "";
    [Url("page", History = true)] public int Page { get; set; } = 1;

    /// <summary>Loaded before each render; not state (no public setter).</summary>
    public Paginator<Post> Results { get; private set; } = null!;

    public override async Task Rendering()
    {
        var term = Search.Trim();
        Results = await Post.Scope(Post.Latest)
            .Where(p => term == "" || p.Title.Contains(term) || p.Body.Contains(term))
            .With(p => p.User)
            .Paginate(10, Page);
    }

    // A new search starts at the first page.
    public void UpdatedSearch() => Page = 1;

    public void GoToPage(int page) => Page = Math.Max(1, page);

    /// <summary>Someone published a post (broadcast on the "posts" channel, forwarded by the layout): show it.</summary>
    [On("post-created")]
    public void Refresh() { }

    public async Task Delete(long id)
    {
        var post = await Post.FindOrFail(id);
        await Gate.Authorize("delete", post);   // PostPolicy; 403 for someone else's post
        await post.Delete();
        Dispatch("post-deleted", new { id });
    }
}
```

<a name="render-the-results-and-controls"></a>

## Render the results and controls

```html
@model PostSearch
<div data-live-example>
    <div class="mb-4 flex items-center gap-3">
        <input type="search" live:model.live.debounce.300ms="Search" placeholder="Search posts&hellip;" class="w-full rounded border p-2" />
        <span live:loading class="text-sm text-gray-500">Searching&hellip;</span>
    </div>
    <div live:loading.class="opacity-50" live:target="Search,GoToPage">
        @forelse (var post in Model.Results.Items)
            <article live:key="post-{{ post.Id }}" class="mb-4 rounded bg-white p-4 shadow-sm">
                <div class="flex items-start justify-between">
                    <a href="{{ Route('posts.show', new { post = post.Id }) }}" class="text-lg font-semibold">{{ post.Title }}</a>
                    @can('delete', post)
                        <button type="button" live:click="Delete({{ post.Id }})" live:confirm="Delete this post?"
                                class="text-sm text-red-600">Delete</button>
                    @endcan
                </div>
                <p class="text-sm text-gray-500">by {{ post.User?.Name }}</p>
                <p class="mt-2">{{ post.Excerpt }}</p>
            </article>
        @empty
            <p class="text-gray-500">{{ Model.Search == "" ? "No posts yet." : "No posts match your search." }}</p>
        @endforelse
    </div>
    <div class="mt-6 flex justify-between text-sm">
        @if (!Model.Results.OnFirstPage)
            <button type="button" live:click="GoToPage({{ Model.Page - 1 }})">&larr; Newer</button>
        @else
            <span></span>
        @endif
        @if (Model.Results.HasMorePages)
            <button type="button" live:click="GoToPage({{ Model.Page + 1 }})">Older &rarr;</button>
        @endif
    </div>
</div>
```

<a name="state-and-authorization"></a>

## State and authorization

`Results` has a private setter, so it is recomputed before rendering rather than copied into writable snapshot state. `Page` is browser-controlled even when the UI only shows valid links. Validate or clamp it for your domain and scope the query to records the current user may read. The sample’s posts are public to authenticated readers. For several independent lists, use separate components and unique URL parameter names. A search-change hook resets the page; direct assignments made by another action must reset it explicitly.

[Paginator reference](pagination.md) · [Query-string state](live-features-url-query-parameters.md)

## SampleApp screenshot

SampleApp search results with query-string state. This illustrates the rendered component, not every snippet on this page.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/live/search-dark.png">
  <img src="images/live/search.png" width="720" alt="SampleApp search results with query-string state">
</picture>
