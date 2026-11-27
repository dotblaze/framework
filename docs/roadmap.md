# Roadmap

- [Planned](#planned)
- [Known Gaps](#known-gaps)

<a name="planned"></a>

## Planned

- [ ] **A license.** The packages on nuget.org do not declare one yet; see [Releasing](contributions.md#releasing).
- [ ] **Declaring the API stable (`1.0`).** Use DotBlaze in internal projects first, then freeze the public API.
- [ ] **AI SDK package.** A C#/.NET counterpart to the [Laravel AI SDK](https://laravel.com/framework/docs/ai-sdk), using [laravel/ai](https://github.com/laravel/ai) as the feature reference.
    - Unified multi-provider API, agents, conversation storage, structured output, tool calling (including MCP tools), and streaming.
    - Image generation, audio generation/transcription, embeddings, reranking, classification, files, and vector stores.
    - Queue/broadcast integration, provider failover, usage tracking, and testing fakes.
- [ ] **MCP package.** A C#/.NET counterpart to [Laravel MCP](https://laravel.com/framework/docs/mcp), using [laravel/mcp](https://github.com/laravel/mcp) as the feature reference.
    - Model Context Protocol servers over HTTP and local stdio, exposing tools, resources, resource templates, and prompts.
    - JSON Schema input/output definitions, argument validation, dependency injection, authentication/authorization, and streaming responses.
    - Client connections to external MCP servers, CLI generators, MCP Inspector integration, and testing helpers.

<a name="known-gaps"></a>

## Known Gaps

These Laravel features are not built and are not planned yet:

- Inertia starter kits (React or Vue). DotBlaze's front end is Blade or Razor views, Tailwind, and Alpine, with [live components](live.md).
- First-party packages like Scout (full-text search) and Cashier (billing).
- Interactive prompts (`ask`, `confirm`), tables, and progress bars in console commands.
