# Roadmap

- [Planned](#planned)
- [Implemented](#implemented)
- [Known Gaps](#known-gaps)
- [Using Available APIs Today](#using-available-apis-today)

<a name="planned"></a>

## Planned

- [ ] **A license.** The packages on nuget.org do not declare one yet; see [Releasing](contributions.md#releasing).
- [ ] **Declaring the API stable (`1.0`).** Use DotBlaze in internal projects first, then freeze the public API.
- [ ] **MCP package.** A C#/.NET counterpart to [Laravel MCP](https://laravel.com/framework/docs/mcp), using [laravel/mcp](https://github.com/laravel/mcp) as the feature reference.
    - Model Context Protocol servers over HTTP and local stdio, exposing tools, resources, resource templates, and prompts.
    - JSON Schema input/output definitions, argument validation, dependency injection, authentication/authorization, and streaming responses.
    - Client connections to external MCP servers, CLI generators, MCP Inspector integration, and testing helpers.

<a name="implemented"></a>

## Implemented

- [x] **[AI SDK package](ai-sdk.md).** `DotBlaze.AI`, using [laravel/ai](https://github.com/laravel/ai) as the feature reference.
    - Laravel-style named agents, fluent feature builders, and per-feature fakes; see the [API correspondence](ai-sdk.md#laravel-style-api).
    - Multi-provider agents, database conversations, structured output, .NET/MCP tools, and streaming.
    - Images, speech/transcription, embeddings, Cohere reranking, chat-based classification, files, and vector stores.
    - Queue/broadcast integration, transient-error failover, usage events, and strict testing fakes.
    - Prompt/queue attachments, bounded conversation context, owner-scoped pagination/deletion, agent middleware, and Vercel/AG-UI output streams.
    - Provider-hosted search/code tools, image edits, speaker transcripts, cached/multimodal embeddings, Gemini media, metadata-filtered retrieval, and `make:agent`/`make:tool`.
    - Agent configuration attributes (provider/failover, model, cheapest/smartest tiers, temperature, tokens, steps, timeout), lifecycle events, stream and queue `Then`/`Catch`, probability classification, Anthropic prompt caching and `pause_turn` resumption, and cost estimates.
    - Azure OpenAI, xAI, Groq, Mistral, DeepSeek, OpenRouter, Ollama, ElevenLabs, Jina, and Voyage AI drivers, Cohere embeddings, and Gemini files/file search stores.
    - See the [provider matrix](ai-sdk.md#providers) for built-in connections and .NET adapter support.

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
