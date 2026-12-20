# Roadmap

- [Known Gaps](#known-gaps)
- [Using Available APIs Today](#using-available-apis-today)


<a name="known-gaps"></a>

## Known Gaps

[Operations and optional clients](operations.md) documents the local previews for phases 3 through 6. Blade and [Live](live.md) remain the defaults. Vue and React use the experimental Visit contract. Inertia interoperability and standalone starter generation remain open.

Scout includes a memory index and an unverified Meilisearch adapter. Cashier uses a local payment simulator. Production provider validation and release checks remain open. See the [implementation record](../plans/07-fase-3-6.md).


<a name="using-available-apis-today"></a>

## Using Available APIs Today

Use the [complete application example](examples.md) for a working baseline. A roadmap entry is not an API contract and does not imply a package is published.

For instance, a basic title filter can use the current model query API; it is not a full-text search index:

```csharp
// Method inside the walkthrough's Blog.Controllers.PostController.
public async Task<IActionResult> Search(string term = "")
{
    term = term.Trim();
    if (term.Length > 100)
        return BadRequest(new { message = "Search terms must be at most 100 characters." });

    var posts = await Post.Where(post => post.Title.Contains(term))
        .OrderByDesc(post => post.Id)
        .Take(20)
        .Get();
    return Json(posts);
}
```

Add `Route.Get<Blog.Controllers.PostController>("/post-search", c => c.Search).Middleware("auth");` inside `Web.Map()`. After creating a post titled “Hello”, open `/post-search?term=Hello` while signed in. Matching behavior follows your database's collation; an empty term returns the latest 20 posts. Large search requirements need a separately chosen search implementation.
