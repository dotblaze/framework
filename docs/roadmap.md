# Roadmap

- [Planned](#planned)
- [Editor Tooling](#editor-tooling)
- [Package Author Ecosystem](#package-author-ecosystem)
- [Known Gaps](#known-gaps)
- [Using Available APIs Today](#using-available-apis-today)

<a name="package-author-ecosystem"></a>

## Package Author Ecosystem

Build on existing [package discovery, resource publishing and commands](packages.md), `DotBlaze.Testing`, and NuGet. Do not introduce another package registry or require new core abstractions without a concrete need.

- [ ] **Official package template.** A proposed `dotnet new dotblaze-package` template with a provider, discovery metadata, minimal tested example, README and NuGet metadata. Avoid unused generated folders.
- [ ] **Package testing path.** Reuse the small-host pattern; test discovery/provider startup and install the packed NuGet into an application created from the official template, not only project references. Add shared helpers only when the existing testing package cannot cover the scenario cleanly.
- [ ] **Compatibility contract.** Document public versus internal APIs, supported .NET/DotBlaze versions, breaking-change/deprecation policy, upgrade guides, licensing and official/community package naming.
- [ ] **Curated package directory.** Begin with documentation listing purpose, maintainer, repository, supported versions and maintenance status; use NuGet for distribution. Defer marketplace accounts, ratings and installation services.
- [ ] **Editor/package integration.** Installed component packages should participate in editor completion/navigation through existing declarations or metadata, without a second manually maintained component list.

Suggested sequence: package template/compatibility guidance and the initial editor extension, an early IntelliSense feasibility check, package-aware component tooling, then a curated directory as community packages become available. The extension is maintained and released separately; unchecked entries describe ecosystem goals, not a complete inventory of its current capabilities or a published API contract.

<a name="known-gaps"></a>

## Known Gaps

These Laravel features are not built and are not planned yet:

- Inertia starter kits (React or Vue). DotBlaze's front end is Blade or Razor views, Tailwind, and Alpine, with [live components](live.md).
- First-party packages like Scout (full-text search) and Cashier (billing).
- Interactive prompts (`ask`, `confirm`), tables, and progress bars in console commands.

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
