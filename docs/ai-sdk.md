# AI SDK

- [Installation and Configuration](#installation)
- [Laravel-style API](#laravel-style-api)
- [Providers](#providers)
    - [Native HTTP Gateways](#native-gateways)
    - [Custom Gateways](#custom-gateways)
- [Agents](#agents)
- [Conversations](#conversations)
- [Attachments](#attachments)
- [Agent Middleware](#agent-middleware)
- [Structured Output and Classification](#structured-output)
- [Tools and MCP](#tools)
    - [Provider-hosted Tools](#provider-tools)
    - [Defining a Tool Class](#defining-a-tool-class)
    - [Registering Tools on an Agent](#registering-agent-tools)
    - [Calling an Agent with Tools](#calling-agent-tools)
    - [Asynchronous Tools and Dependency Injection](#async-tools)
    - [Arguments, Validation, and Errors](#tool-validation)
    - [Runtime Tool Overrides](#runtime-tools)
    - [Queueing Agents with Tools](#queueing-tools)
    - [Testing Tool Calls](#testing-tool-calls)
    - [MCP Tools](#mcp-tools)
- [Streaming](#streaming)
- [Images, Audio, and Retrieval](#generation)
- [Files and Vector Stores](#files)
- [Queues and Broadcasting](#queues)
- [Failover and Usage](#failover)
- [Testing](#testing)
- [Complete Example: Authenticated Assistant](#complete-example)
- [Complete Offline Self-Check](#offline-example)

<a name="installation"></a>

## Installation and Configuration

`DotBlaze.AI` is an optional package targeting .NET 10. Its fluent API follows the [Laravel AI SDK](https://laravel.com/framework/docs/ai-sdk), using C# method names, `Task`/`await`, and `Microsoft.Extensions.AI` chat and tool types.

The built-in OpenAI, OpenAI-compatible, Anthropic, and Gemini chat gateways make HTTP requests directly. `Microsoft.Extensions.AI` supplies the common types and tool-invocation loop; no OpenAI SDK dependency is required.

```shell
dotnet add package DotBlaze.AI
dotblaze migrate
```

DotBlaze discovers the package's service provider and conversation migration automatically. Generation without stored conversations does not need the database tables.

Use `DotBlaze` for the `Ai` facade, `DotBlaze.ArtificialIntelligence` for the AI classes, and `Microsoft.Extensions.AI` for chat/tool types. Constructor injection is supported through `IAi` and `IConversationStore`.

```csharp
using DotBlaze;
using DotBlaze.ArtificialIntelligence;
using Microsoft.Extensions.AI;
using Image = DotBlaze.ArtificialIntelligence.Image;
```

The `Image` alias distinguishes AI generation from the raster-processing `DotBlaze.Image` class when both optional packages are installed.

Create `config/Ai.cs`:

```csharp
using DotBlaze;

namespace App.Configuration;

public class AiConfig : ConfigFile
{
    public override object Values() => new
    {
        @default = "openai",
        defaults = new { reranking = "cohere" },
        conversations = new
        {
            tables = new
            {
                conversations = "agent_conversations",
                messages = "agent_conversation_messages",
            },
        },
        providers = new
        {
            openai = new
            {
                driver = "openai",
                key = Env("OPENAI_API_KEY"),
                models = new
                {
                    text = "gpt-4.1-mini",
                    images = "gpt-image-1",
                    audio = "gpt-4o-mini-tts",
                    transcription = "whisper-1",
                    embeddings = "text-embedding-3-small",
                },
            },
            cohere = new { driver = "cohere", key = Env("COHERE_API_KEY") },
            anthropic = new
            {
                driver = "anthropic",
                key = Env("ANTHROPIC_API_KEY"),
                models = new { text = "claude-sonnet-4-5" },
            },
            gemini = new
            {
                driver = "gemini",
                key = Env("GEMINI_API_KEY"),
                models = new
                {
                    text = "gemini-2.5-flash",
                    images = "gemini-2.5-flash-image",
                    audio = "gemini-2.5-flash-preview-tts",
                    transcription = "gemini-2.5-flash",
                    embeddings = "gemini-embedding-2",
                },
            },
            local = new
            {
                driver = "openai-compatible",
                url = "http://localhost:11434/v1",
                models = new { text = "llama3.2", embeddings = "nomic-embed-text" },
            },
        },
    };
}
```

The model values above are the built-in defaults. Cohere defaults to `rerank-v3.5`. OpenAI-compatible endpoints require a URL and a model for each generation feature used; the key is optional. Models and feature availability depend on the endpoint. `url` includes the API version path, such as `/v1`; it may also override a native provider's base URL.

Environment variables such as `ai__default=local` and `ai__providers__local__models__text=llama3.2` override configuration. `OPENAI_API_KEY`, `ANTHROPIC_API_KEY`, `GEMINI_API_KEY`, and `COHERE_API_KEY` are also read directly when no configured key exists.

<a name="laravel-style-api"></a>

## Laravel-style API

| Laravel | DotBlaze |
|---|---|
| `SalesCoach::make()->prompt('...')` | `await SalesCoach.Make().Prompt("...")` |
| `(new SalesCoach)->prompt('...')` | `await new SalesCoach().Prompt("...")` |
| `agent()->prompt('...')` | `await Ai.Agent().Prompt("...")` |
| `Image::of('...')->landscape()->generate()` | `await Image.Of("...").Landscape().Generate()` |
| `Audio::of('...')->voice('coral')->generate()` | `await Audio.Of("...").Voice("coral").Generate()` |
| `Transcription::fromStorage('audio.mp3')->generate()` | `await Transcription.FromStorage("audio.mp3").Generate()` |
| `Embeddings::for($texts)->dimensions(1536)->generate()` | `await Embeddings.For(texts).Dimensions(1536).Generate()` |
| `Reranking::of($documents)->limit(5)->rerank('query')` | `await Reranking.Of(documents).Limit(5).Rerank("query")` |
| `Document::fromPath('notes.txt')->put()` | `await Files.Document.FromPath("notes.txt").Put()` |
| `Stores::create('Knowledge')` | `await Stores.Create("Knowledge")` |
| `SalesCoach::fake(['Answer'])` | `SalesCoach.Fake("Answer")` |

The fluent classes use the same validation, provider selection, failover, and usage tracking as `Ai.Generate(new GenerateImages(...))` and the injectable `IAi` service. Those lower-level request APIs are also available.

<a name="providers"></a>

## Providers

| Connection | Supported operations |
|---|---|
| OpenAI | Responses API agents/tools/structured output/streaming/classification; hosted web/file search and code execution; images/edits, speech, transcription/diarization, embeddings, files, vector stores |
| OpenAI-compatible | Chat Completions agents/tools/structured output/streaming/classification, plus generation/storage endpoints implemented by your provider |
| Anthropic (native Messages API) | Chat, function/MCP tools, hosted web search/code execution, structured output, streaming, chat-based classification, image/PDF inputs |
| Gemini (native generateContent API) | Chat, function/MCP tools, hosted web/file search/code execution, structured output, streaming, classification; image generation/editing, PCM/WAV speech, transcription, text/multimodal embeddings |
| Cohere | Reranking |
| Keyed `IAiGateway` | Custom configurable chat drivers, reusable across named providers |
| Keyed `IChatClient` | Chat, tools, structured output, classification, streaming, subject to the adapter's capabilities |
| Keyed `IAiGenerator` | Custom generation/retrieval implementations |

OpenAI-compatible URLs can connect to services such as Ollama, DeepSeek, or Gemini's OpenAI-compatible endpoint. You may also register an existing `Microsoft.Extensions.AI.IChatClient` adapter for a particular provider:

```csharp
services.AddKeyedSingleton<IChatClient>("custom", (sp, key) => CreateYourChatClient());
```

Here, `CreateYourChatClient()` is your application's adapter factory. Use the registered name with `new AiOptions("custom")`. DI owns registered clients; the AI SDK does not dispose them after requests. Custom media providers implement `IAiGenerator` and are registered the same way.

<a name="native-gateways"></a>

### Native HTTP Gateways

Use the configured provider name directly:

```csharp
var openai = await Ai.Agent("Answer concisely.")
    .Prompt("Explain dependency injection.", provider: "openai");

var claude = await Ai.Agent("Answer concisely.")
    .Prompt("Explain dependency injection.", provider: "anthropic");

var gemini = await Ai.Agent("Answer concisely.")
    .Prompt("Explain dependency injection.", provider: "gemini");
```

These gateways use `HttpClient` against the native APIs. The named `DotBlaze.AI` client's timeout covers both headers and the complete response body for chat, media, retrieval, and storage:

| Driver | Gateway / chat endpoint | Default base URL | Authentication |
|---|---|---|---|
| `openai` | `OpenAiGateway` → `responses` | `https://api.openai.com/v1/` | `Authorization: Bearer ...` |
| `openai-compatible` | `OpenAiCompatibleGateway` → `chat/completions` | Configured `url`, including its API version path | Bearer token when a key is present |
| `anthropic` | `AnthropicGateway` → `messages` | `https://api.anthropic.com/v1/` | `x-api-key`, with `anthropic-version: 2023-06-01` |
| `gemini` | `GeminiGateway` → `generateContent` / `streamGenerateContent` | `https://generativelanguage.googleapis.com/v1beta/` | `x-goog-api-key` |

They translate one model step at a time. The existing agent pipeline executes tools, feeds results into subsequent steps, and stores completed conversation turns. All gateways use the same `Prompt` / `Stream` API.

The OpenAI gateway sends Responses API `input` items, flat function definitions, `function_call` / `function_call_output` items, and `max_output_tokens`. It uses `store: false` and resends local history, requesting `reasoning.encrypted_content` so reasoning IDs and encrypted state survive tool steps and database continuation. Existing stored Chat Completions messages and tool results are also mapped into Responses input; no conversation migration is needed. Gemini tool-call thought signatures likewise survive continuation.

The compatible gateway independently uses Chat Completions `messages`, nested function definitions, `tool_calls`, and `max_tokens`. An endpoint implementing only Chat Completions should use `driver = "openai-compatible"` with its URL, key, and model configured.

`Structured<T>()` sends OpenAI Responses `text.format`, Chat Completions `response_format.json_schema`, Anthropic `output_config.format`, or Gemini `generationConfig.responseJsonSchema`. Use a model that supports native structured output. Anthropic requires an explicit schema; plain `ChatResponseFormat.Json` without a schema is unsupported. Some Anthropic schema constraints are expressed as descriptions because its schema subset does not accept them; the agent still performs its documented deserialization and top-level data-annotation checks.

Common chat options include model, instructions, temperature, output-token limits, top-p, function tools, and tool choice. Anthropic/Gemini and OpenAI-compatible endpoints also map top-k and stop sequences. Gemini and OpenAI-compatible map seed and frequency/presence penalties. The Responses gateway rejects those Chat Completions-only options rather than silently discarding them.

OpenAI Responses maps `Reasoning.Effort` and requests concise/detailed provider summaries for `Reasoning.Output.Summary` / `Full`. The compatible gateway maps `Reasoning.Effort` only. Explicit reasoning configuration on Anthropic/Gemini is unsupported. Responses streams map `response.*` SSE events; tool calls are released only after a valid terminal response. A token-limited text response reports `ChatFinishReason.Length`, while incomplete tool-call steps fail without executing their tools.

Provider-managed continuation tokens (`previous_response_id` / conversation IDs), background responses, and `RawRepresentationFactory` are unsupported by these HTTP gateways. Use `Agent.Continue()` for database-backed continuation. Non-streamed `ChatResponse.RawRepresentation` contains the provider's JSON as a `JsonElement`, and HTTP failures surface as `HttpRequestException`.

Gemini generation uses `generateContent` and `batchEmbedContents`. Gemini file/store management is not included; native file search accepts store names created with Google's APIs. Models must support the selected endpoint and feature. The configured model names can be changed independently for every feature.

<a name="custom-gateways"></a>

### Custom Gateways

Implement `IAiGateway` to register a reusable chat driver, similar to Laravel's gateway boundary:

```csharp
public interface IAiGateway
{
    IChatClient CreateChatClient(
        string provider,
        IConfigurationSection configuration,
        string? model = null);
}
```

`provider` is the configured name, and `configuration` is its `ai:providers:{name}` section. `model` contains an explicit `AiOptions.Model` override when provided; the client should otherwise use its configuration/default and honor per-request `ChatOptions.ModelId`. Return a new, caller-owned `IChatClient`: the manager disposes it after the model step or stream ends.

For example, an application gateway can reuse the native Anthropic HTTP implementation for a company proxy. Create `app/Ai/Gateways/CompanyGateway.cs`:

```csharp
using DotBlaze.ArtificialIntelligence;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

namespace App.Ai.Gateways;

public sealed class CompanyGateway(IHttpClientFactory http) : IAiGateway
{
    public IChatClient CreateChatClient(
        string provider, IConfigurationSection configuration, string? model = null)
    {
        return new AnthropicGateway(http)
            .CreateChatClient(provider, configuration, model);
    }
}
```

Register the **driver name** in an application provider's `Register` method:

```csharp
services.AddKeyedSingleton<IAiGateway, App.Ai.Gateways.CompanyGateway>("company");
```

Then add a named provider to `AiConfig.Values()`:

```csharp
company = new
{
    driver = "company",
    url = "https://ai.example.com/anthropic/v1/",
    key = Env("COMPANY_AI_KEY"),
    models = new { text = "claude-sonnet-4-5" },
    headers = new Dictionary<string, string> { ["X-Tenant"] = "sales" },
},
```

Call it with `provider: "company"`. Multiple provider entries may select the same driver with different URLs, credentials, headers, or models. All built-in chat and generation/storage requests read the optional `headers` section for custom request headers. A Responses API proxy can reuse `OpenAiGateway`; a Chat Completions proxy should reuse `OpenAiCompatibleGateway`.

For a different wire protocol, return your own `IChatClient` implementation from the gateway. The implementations in `src/DotBlaze.AI/Gateways/OpenAiGateway.cs`, `OpenAiCompatibleGateway.cs`, `AnthropicGateway.cs`, and `GeminiGateway.cs` show message/tool mapping, JSON Schema output, SSE parsing, and usage translation. A gateway performs one provider step; it should not run tools or implement its own agent loop. Respect cancellation, preserve tool-call IDs and provider metadata needed on subsequent steps, and propagate failures instead of returning an empty successful response. Normalize transport failures to `HttpRequestException` with the HTTP status code so the manager can apply its transient-error failover rules.

Resolution order is a keyed `IChatClient` for the **provider name**, a keyed `IAiGateway` for the **driver name**, then the built-in driver. Registering an `IAiGateway` under a built-in driver name replaces that driver's chat implementation. Existing failover and usage recording apply to gateway-created clients too.

<a name="agents"></a>

## Agents

```csharp
var response = await Ai.Agent("You are a concise sales coach.")
    .Prompt("How should I follow up after a demo?");

var text = response.Text;
var usage = response.Usage;
```

Define a named agent using the same self-typed pattern as DotBlaze models:

Generate the class with `dotblaze make:agent SalesCoach`. Tools can be generated with `dotblaze make:tool SumTool`. These write to `app/Ai/Agents` and `app/Ai/Tools`; install `DotBlaze.AI` before compiling the agent. Nested names and the usual `--force` behavior are supported.

```csharp
public sealed class SalesCoach : Agent<SalesCoach>
{
    public override string Instructions { get; init; } =
        "Analyze sales conversations and suggest the next action.";
}

var response = await SalesCoach.Make().Prompt(
    "Review this transcript...", provider: "openai", model: "gpt-4.1-mini");
```

`SalesCoach.Make()` and `Ai.Agent<SalesCoach>()` create a new instance through DI. You may pass constructor arguments to `Make(...)`; remaining dependencies come from the container. Agents without constructor dependencies can also be instantiated with `new SalesCoach()`. Services are resolved from the current scope when used. Explicit `IAi` and `IConversationStore` constructor injection is still supported.

Use named `provider` and `model` arguments on `Prompt`, `Stream`, and `Structured<T>`. Pass `AiOptions` for failover and `ChatOptions` for temperature, output limits, or other .NET chat settings. Named provider/model arguments override `AiOptions`, and its model overrides `ChatOptions.ModelId`. Async methods accept a cancellation token.

<a name="conversations"></a>

## Conversations

```csharp
var first = await SalesCoach.Make()
    .ForUser("12")
    .Prompt("My customer needs a lower price.");

var next = await SalesCoach.Make()
    .Continue(first.ConversationId!, "12")
    .Prompt("What should I offer?");
```

Choose the user ID from the authenticated application context. The database store accepts non-negative numeric IDs (up to `long.MaxValue`), passed as strings to `ForUser` / `Continue`, and stores them in nullable BIGINT `user_id` columns. Keys such as `"user:12"` or `"tenant:4:user:12"` are not supported by this store. Stored conversations are scoped to both user and agent class. Continuing with a different user or class fails before contacting the provider. Multi-tenant applications must use globally unique user IDs or a custom `IConversationStore` with tenant scoping.

`ContinueOrStart(conversationId, asUser)` starts a conversation when the ID is null, and continues it otherwise. `ForParticipant(key)` is an alias for `ForUser(key)`.

`agent_conversations` stores `id`, `user_id`, `title`, `version`, and timestamps. The title is the first user message truncated to 255 characters. `agent_conversation_messages` stores one row per chat message with `id`, `conversation_id`, `user_id`, `agent`, `role`, `content`, `attachments`, `steps`, `usage`, `meta`, `status`, and timestamps. Neither table uses `participant_type` or `participant_id`. JSON `steps` retain the complete .NET chat message, including tool calls, results, and provider metadata; `meta.sequence` preserves message order even when timestamps match. `attachments` contains media/file content and `usage` contains any message-level usage details.

Customize the names through `ai.conversations.tables.conversations` and `ai.conversations.tables.messages` in `config/Ai.cs` (shown above). Both the store and migration, including rollback, use these settings. Set them before running `dotblaze migrate`; changing config alone does not rename existing tables.

Concurrent updates retain a `version` check: a stale completion throws rather than overwriting another turn. The conversation update and all message inserts run in one transaction. A stream is stored only after full enumeration. Failed or abandoned turns are not stored; tools may already have executed, so do not blindly retry side-effecting tools.

**Existing installations:** if the original `ai_conversations` migration has already run, it will not run again. Add an application migration that calls `new CreateAiConversationsTable().Up()` to create the new tables, then explicitly map old owner keys to numeric user IDs and import their history before switching traffic. Keep the old table and application version available for rollback; existing data is not converted automatically. Do not change table-name config while old and new application versions are sharing the same deployment.

Without `ForUser` or `Continue`, prompts are independent. Supply explicit history with `WithMessages(IEnumerable<ChatMessage>)`, including .NET image/document content where the provider supports it. Explicit history and stored conversations cannot be combined. Use a separate agent instance for each conversation.

### Context limits and conversation management

Limit the number of **prior user turns** sent to the model:

```csharp
var response = await SalesCoach.Make()
    .Continue(conversationId, userId)
    .WithContextLimit(20)
    .Prompt("Continue.");
```

Alternatively, override `public override int? MaxConversationTurns => 20;` on the agent. The default is `null` for compatibility. A turn includes all its tool calls, results, and assistant messages; trimming never separates a result from its call. System/developer instructions are retained. The database store loads only the retained turns, while the full history stays in the database and message sequences continue from the original count. This is a turn limit, not a token counter: one very large turn still needs application-level size limits.

The injected store provides owner- and agent-scoped listing, message pagination, and transactional deletion:

```csharp
var store = ServiceScope.Current.GetRequiredService<IConversationStore>();
var agentType = typeof(SalesCoach).FullName!;
var conversations = await store.Paginate(userId, agentType, perPage: 20, page: 1);
var messages = await store.PaginateMessages(conversationId, userId, agentType, perPage: 25);
await store.Delete(conversationId, userId, agentType);
```

These return DotBlaze `Paginator<T>` values. Conversations are newest-updated first; messages are newest-sequence first, including when timestamps match. Page sizes are 1–100. Deletion removes the conversation and its messages together and rejects a concurrent update. A different owner or agent cannot read or delete the conversation. Custom stores may implement the new management methods; their defaults throw `NotSupportedException`. `LoadRecent` defaults to loading and trimming for existing custom stores; override it for efficient bounded reads.

<a name="attachments"></a>

## Attachments

`Prompt`, `Structured<T>`, `Stream`, `Queue`, and `BroadcastOnQueue` accept an `attachments` argument. It belongs to the current user message and works with `ForUser` and `Continue`:

```csharp
var pdf = await Files.Document.FromStorage("manual.pdf").ToContent("application/pdf");
var image = new DataContent(await File.ReadAllBytesAsync("photo.png"), "image/png");
var response = await SalesCoach.Make().ForUser(userId)
    .Prompt("Summarize this document and image.", attachments: [pdf, image]);

await SalesCoach.Make().Continue(response.ConversationId!, userId)
    .Queue("Check this version.", attachments: [pdf]).OnQueue("ai");
```

Use `DataContent` for bytes, `UriContent` for a provider-readable URL, or `Files.Document.FromId(id).ToContent(mediaType)` for a hosted file. Support varies by provider; hosted OpenAI file IDs are not Gemini file URIs. File sources are read by `ToContent` before dispatch, and inline bytes are serialized into the queue payload. Validate upload sizes in the application. Attachments are stored with completed turns; abandoned streams are not saved.

<a name="agent-middleware"></a>

## Agent Middleware

Override `Middleware()` to wrap the complete agent tool loop using standard .NET `DelegatingChatClient` implementations:

```csharp
public override IEnumerable<Func<IChatClient, IChatClient>> Middleware() =>
[
    inner => new RequestLoggingClient(inner, logger),
];
```

`RequestLoggingClient` is an application class derived from `DelegatingChatClient`. Override `GetResponseAsync` and `GetStreamingResponseAsync` for the paths you need. Wrappers run outermost-first in declaration order, once around the whole tool loop, and must forward cancellation. Their disposal owns the inner client. Queued named agents recreate their middleware through the agent's DI constructor and `Middleware()` method. Structured-output validation and conversation persistence still happen after the pipeline completes successfully.

<a name="structured-output"></a>

## Structured Output and Classification

```csharp
public sealed record Review(string Feedback, int Score);

var result = await SalesCoach.Make().Structured<Review>("Review this call...");
Console.WriteLine(result.Value.Feedback);

var label = await Classification.Of("The delivery was excellent.")
    .Labels("positive", "neutral", "negative")
    .Classify(provider: "openai");
```

Structured output sends a JSON Schema derived from the C# type, deserializes with required constructor parameters and nullable annotations enforced, and checks top-level data annotations such as `[Range]`. Invalid output is not added to conversation history.

Classification uses a chat model with a constrained label schema and rejects labels outside the supplied set. It returns one label; Laravel's experimental probability-based Boolean/Choice/Score question API is not implemented.

<a name="tools"></a>

## Tools and MCP

Tools give the model access to your application's code. A tool is an ordinary C# method wrapped with `AIFunctionFactory.Create`. The wrapper exposes its name, description, and argument schema to the model; the agent invokes the method when the model requests it.

<a name="provider-tools"></a>

### Provider-hosted Tools

The installed `Microsoft.Extensions.AI` types also enable tools executed by the provider:

```csharp
public override IEnumerable<AITool> Tools() =>
[
    new HostedWebSearchTool(),
    new HostedFileSearchTool
    {
        Inputs = [new HostedVectorStoreContent("vs_123")],
        MaximumResultCount = 5,
    },
    new HostedCodeInterpreterTool
    {
        Inputs = [new HostedFileContent("file_123")],
    },
];
```

This complete combination targets OpenAI. Anthropic supports web search and code execution without `Inputs`; it does not offer this file-search tool. Gemini supports all three, with `fileSearchStores/...` names, no `MaximumResultCount`, and no code-execution `Inputs`. OpenAI-compatible Chat Completions rejects hosted tools. Function/MCP tools can still be included on the same agent when the provider/model supports the combination.

Tool constructors accept provider-specific `AdditionalProperties`, such as OpenAI file-search `filters` (`new VectorSearchFilter("tenant", "a").ToProviderFilter()`) or Gemini `metadataFilter`. The tool type/name cannot be overridden. Hosted results are represented by `ToolCallContent` / `ToolResultContent`, never executed as local functions, and their provider payloads survive stored continuation. Inspect `AdditionalProperties["dotblaze.provider.openai"]` (or `anthropic` / `gemini`) for those payloads, and `AdditionalProperties["dotblaze.citations"]` on response content for citations/grounding.

Anthropic code containers are retained in conversation metadata. A `pause_turn` server-tool response fails explicitly rather than storing an unfinished answer; automatic resumption of those long-running server-tool turns is not provided.

The examples below use this application layout. Replace `App` with your application's root namespace:

```text
app/
  Ai/
    Agents/
      MathAgent.cs
      WeatherAgent.cs
    Tools/
      SumTool.cs
      GetWeatherTool.cs
  Providers/
    WeatherToolsProvider.cs
```

`MathAgent` and `SumTool` form a complete, dependency-free tool example. The weather files demonstrate an asynchronous tool with an injected HTTP client.

<a name="defining-a-tool-class"></a>

### Defining a Tool Class

Create `app/Ai/Tools/SumTool.cs`:

```csharp
using System.ComponentModel;

namespace App.Ai.Tools;

public sealed class SumTool
{
    [Description("Add two integers and return their sum.")]
    public int Handle(
        [Description("The first integer.")] int a,
        [Description("The second integer.")] int b)
    {
        return checked(a + b);
    }
}
```

`Handle` is a naming convention: you can wrap any suitable method. The method's `[Description]` describes the tool, and parameter descriptions help the model supply useful arguments. The factory derives the input JSON Schema from the parameter names and C# types. Here, `a` and `b` are required integers.

Return the tool's result directly: a string, number, serializable object, or collection. The pipeline serializes it for the model. Use `Task<T>` or `ValueTask<T>` for asynchronous work.

<a name="registering-agent-tools"></a>

### Registering Tools on an Agent

Create `app/Ai/Agents/MathAgent.cs`:

```csharp
using App.Ai.Tools;
using DotBlaze.ArtificialIntelligence;
using Microsoft.Extensions.AI;

namespace App.Ai.Agents;

public sealed class MathAgent : Agent<MathAgent>
{
    public override string Instructions { get; init; } =
        "Use the sum tool for addition. Report the tool's result.";

    public override IEnumerable<AITool> Tools() =>
    [
        AIFunctionFactory.Create(new SumTool().Handle, name: "sum"),
    ];
}
```

`Tools()` declares the tools this agent exposes. Add more `AIFunctionFactory.Create(...)` entries to expose more methods, using a distinct, stable name for each. Creating a `.cs` file alone does not expose its methods to the model.

The `SumTool` instance above has no dependencies, so the agent constructs it directly. For tools with dependencies, use the [DI pattern below](#async-tools).

<a name="calling-agent-tools"></a>

### Calling an Agent with Tools

Call the agent inside a DotBlaze request, controller, command, or job:

```csharp
using App.Ai.Agents;

var response = await MathAgent.Make().Prompt(
    "Use sum to calculate 12 + 30.",
    provider: "openai",
    model: "gpt-4.1-mini");

Console.WriteLine(response.Text);
```

`MathAgent.Make()` constructs the agent through the container. This agent can also be instantiated with `new MathAgent()`, since it has no constructor dependencies. In standalone/background code, establish a scope using `ServiceScope.Run(services, ...)`.

A tool-enabled prompt proceeds as follows:

1. The agent sends its instructions, messages, and tool definitions to the provider.
2. The model may request `sum` with arguments such as `{"a":12,"b":30}`.
3. The pipeline binds those arguments and invokes `SumTool.Handle(12, 30)`.
4. It sends the result, `42`, back to the model.
5. The model returns a final answer or requests another tool.

The model decides whether a tool is needed; merely providing a tool does not guarantee a call. The provider/model must support tool calling.

`Stream(...)` uses the same tool pipeline:

```csharp
await foreach (var update in MathAgent.Make().Stream(
    "Use sum to calculate 12 + 30.",
    cancellationToken: cancellationToken))
{
    Console.Write(update.Text);
}
```

`cancellationToken` is the caller's token, such as `HttpContext.RequestAborted`. Inspect `update.Contents` for tool-related content rather than expecting every update to contain text.

<a name="async-tools"></a>

### Asynchronous Tools and Dependency Injection

For an HTTP-backed tool, inject `IHttpClientFactory` and accept a `CancellationToken` in the handler.

Create `app/Ai/Tools/GetWeatherTool.cs`:

```csharp
using System.ComponentModel;
using System.Text.Json;

namespace App.Ai.Tools;

public sealed record WeatherReading(
    double Latitude, double Longitude, double TemperatureCelsius);

public sealed class GetWeatherTool(IHttpClientFactory clients)
{
    [Description("Get the current temperature in Celsius for geographic coordinates.")]
    public async Task<WeatherReading> Handle(
        [Description("Latitude between -90 and 90.")] double latitude,
        [Description("Longitude between -180 and 180.")] double longitude,
        CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(latitude) || latitude is < -90 or > 90)
            throw new ArgumentOutOfRangeException(nameof(latitude));
        if (!double.IsFinite(longitude) || longitude is < -180 or > 180)
            throw new ArgumentOutOfRangeException(nameof(longitude));

        using var client = clients.CreateClient("weather");
        var url = FormattableString.Invariant(
            $"forecast?latitude={latitude}&longitude={longitude}&current=temperature_2m&temperature_unit=celsius");
        using var response = await client.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var json = await JsonDocument.ParseAsync(
            stream, cancellationToken: cancellationToken);
        var temperature = json.RootElement
            .GetProperty("current")
            .GetProperty("temperature_2m")
            .GetDouble();

        return new WeatherReading(latitude, longitude, temperature);
    }
}
```

Register the tool and its named HTTP client in `app/Providers/WeatherToolsProvider.cs`:

```csharp
using App.Ai.Tools;
using DotBlaze;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace App.Providers;

public sealed class WeatherToolsProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config)
    {
        services.AddHttpClient("weather", client =>
        {
            client.BaseAddress = new Uri("https://api.open-meteo.com/v1/");
            client.Timeout = TimeSpan.FromSeconds(10);
        });
        services.AddScoped<GetWeatherTool>();
    }
}
```

DotBlaze discovers application [service providers](providers.md) automatically. The weather example calls Open-Meteo over HTTP; its timeout and HTTP failures are handled by the tool pipeline.

Create `app/Ai/Agents/WeatherAgent.cs`:

```csharp
using App.Ai.Tools;
using DotBlaze.ArtificialIntelligence;
using Microsoft.Extensions.AI;

namespace App.Ai.Agents;

public sealed class WeatherAgent(GetWeatherTool weather) : Agent<WeatherAgent>
{
    public override string Instructions { get; init; } =
        "Use get_weather for temperatures. Ask for coordinates if they are unknown.";

    public override IEnumerable<AITool> Tools() =>
    [
        AIFunctionFactory.Create(weather.Handle, name: "get_weather"),
    ];
}
```

Then use `Make()` so the container supplies `GetWeatherTool`:

```csharp
using App.Ai.Agents;

var response = await WeatherAgent.Make().Prompt(
    "What is the temperature at latitude -6.2, longitude 106.8?",
    cancellationToken: cancellationToken);
```

The .NET pipeline supplies the handler's `CancellationToken`; it is not a model-supplied argument and is excluded from the input schema. Pass it to the tool's asynchronous operations.

The same constructor-injection pattern works for database or application services. Keep credentials and authenticated-user/tenant context in those services rather than accepting them as model-supplied arguments.

<a name="tool-validation"></a>

### Arguments, Validation, and Errors

- **Schema:** method parameter names, types, and descriptions define the model-facing arguments. Inspect the generated schema with `AIFunctionFactory.Create(tool.Handle, name: "...").JsonSchema`.
- **Validation:** validate domain constraints inside the handler. A description such as “latitude between -90 and 90” explains the rule but does not enforce it. `GetWeatherTool` checks that range before making a request; `SumTool` uses `checked` to reject integer overflow.
- **Results:** return the data the model needs. A record such as `WeatherReading` is serialized as structured tool-result data.
- **Errors:** handler failures use the .NET pipeline's non-detailed tool-error responses, allowing the model to react. Provider failures and caller cancellation can still terminate the operation.
- **Execution:** tools run sequentially. The default limit is ten model iterations, including tool follow-up requests. Override `MaxToolSteps` on the agent to set another limit.

For example, add this property to an agent to limit its model iterations:

```csharp
public override int MaxToolSteps => 5;
```

<a name="runtime-tools"></a>

### Runtime Tool Overrides

Use `WithTools(...)` to replace the tools declared by one agent instance:

```csharp
using App.Ai.Agents;
using App.Ai.Tools;
using Microsoft.Extensions.AI;

var response = await MathAgent.Make()
    .WithTools([AIFunctionFactory.Create(new SumTool().Handle, name: "sum")])
    .Prompt("Use sum to calculate 12 + 30.");
```

For an anonymous agent, supply the tools the same way:

```csharp
var response = await Ai.Agent("Use sum for addition.")
    .WithTools([AIFunctionFactory.Create(new SumTool().Handle, name: "sum")])
    .Prompt("Use sum to calculate 12 + 30.");
```

`WithTools` replaces the declared list rather than appending to it. To retain declared tools, include them explicitly, for example `.WithTools([.. agent.Tools(), extraTool])`. `WithInstructions(...)` overrides instructions for that instance.

<a name="queueing-tools"></a>

### Queueing Agents with Tools

Named agents declaring their tools in `Tools()` can run through the existing queue:

```csharp
await MathAgent.Make()
    .Queue("Use sum to calculate 12 + 30.")
    .OnQueue("ai");
```

For the asynchronous example, the worker resolves `WeatherAgent` and `GetWeatherTool` from its own service scope:

```csharp
await WeatherAgent.Make()
    .BroadcastOnQueue(
        "What is the temperature at latitude -6.2, longitude 106.8?",
        new PrivateChannel("weather.1"))
    .OnQueue("ai");
```

The worker must load the same application and service-provider registrations. Tool instances and delegates are recreated by `Tools()`; they are not serialized into the queue payload. Runtime tool overrides through `WithTools` or `UsingTools` are rejected when queueing. See [Queues and Broadcasting](#queues) for completion events and channel setup.

<a name="testing-tool-calls"></a>

### Testing Tool Calls

Fake the model's tool-call request and its final answer to exercise the real handler without contacting an AI provider. A plain fake text answer only tests the prompt; it does not exercise a tool.

This complete xUnit example assumes the application classes above are referenced by your test project:

```csharp
using System.Text.Json;
using App.Ai.Agents;
using DotBlaze;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

public sealed class MathAgentTests
{
    [Fact]
    public async Task Model_tool_call_executes_sum_and_returns_the_result()
    {
        using var services = new ServiceCollection().BuildServiceProvider();

        await ServiceScope.Run(services, async () =>
        {
            var fake = MathAgent.Fake();
            fake.Respond(new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [
                new FunctionCallContent("call-1", "sum",
                    new Dictionary<string, object?> { ["a"] = 12, ["b"] = 30 }),
            ])));
            fake.Respond(input =>
            {
                var result = Assert.Single(input.Messages
                    .SelectMany(message => message.Contents)
                    .OfType<FunctionResultContent>());
                Assert.Equal("call-1", result.CallId);
                Assert.Equal(42, JsonSerializer.SerializeToElement(result.Result).GetInt32());

                return new ChatResponse(new ChatMessage(ChatRole.Assistant, "42"));
            });

            var response = await MathAgent.Make().Prompt("Use sum to calculate 12 + 30.");

            Assert.Equal("42", response.Text);
            Assert.Equal(2, fake.Calls.Count);
            MathAgent.AssertPromptedTimes(1);
        });
    }
}
```

The test needs no AI credentials or conversation database because the model is faked and the agent does not remember a conversation. There are two underlying model calls but one agent invocation. For HTTP-backed tools, also replace the HTTP handler or injected service in the test container: an AI fake still executes the real tool.

<a name="mcp-tools"></a>

### MCP Tools

The official `ModelContextProtocol` client SDK exposes `McpClientTool` as an `AIFunction`, so its tools work directly:

```csharp
// mcp is a connected ModelContextProtocol.Client.McpClient owned by your app.
var tools = await mcp.ListToolsAsync();
var response = await Ai.Agent("Use the available knowledge tools.")
    .WithTools(tools)
    .Prompt("Find the release notes.");
```

Keep the MCP client alive until generation finishes. Install the MCP client SDK in the application when using it; `DotBlaze.AI` does not bundle an MCP server.

<a name="streaming"></a>

## Streaming

```csharp
await foreach (var update in Ai.Agent().Stream("Explain embeddings."))
    Console.Write(update.Text);
```

Updates are .NET `ChatResponseUpdate` objects: inspect `Contents` for text, tool calls, results, and usage. In an ASP.NET Core endpoint, use the platform's SSE result:

```csharp
return TypedResults.ServerSentEvents(
    Ai.Agent().Stream(prompt, cancellationToken: httpContext.RequestAborted));
```

For remembered streams, the agent's `ConversationId` becomes available after full enumeration.

### Vercel AI SDK and AG-UI

Return a protocol adapter from a minimal API or MVC controller:

```csharp
return SalesCoach.Make()
    .Stream(prompt, cancellationToken: httpContext.RequestAborted)
    .UsingVercelDataProtocol();

// Or, for an AG-UI client:
return SalesCoach.Make()
    .Stream(prompt, cancellationToken: httpContext.RequestAborted)
    .UsingAgentUserInteractionProtocol(threadId: conversationId, runId: runId);
```

The adapters send SSE with text/reasoning start-delta-end events, tool input/results, step boundaries, and terminal success/error events. Vercel responses include `x-vercel-ai-ui-message-stream: v1` and `[DONE]`. AG-UI responses include `RUN_STARTED` and `RUN_FINISHED` or `RUN_ERROR`. Usage and citations use Vercel `data-*` events or AG-UI `CUSTOM` events. Exceptions produce a generic error rather than exposing provider details; disconnects cancel enumeration. These are output adapters: the application reads/validates the frontend request and supplies its prompt/history. Optional message/thread/run IDs describe the frontend protocol and do not authorize database conversation access.

<a name="generation"></a>

## Images, Audio, and Retrieval

Use a feature's entry point, configure it fluently, and await generation:

```csharp
var image = await Image.Of("A mountain at sunrise")
    .Quality("high").Landscape().Timeout(120)
    .Generate(provider: "openai");
await image.StoreAs("sunrise.png");

var audio = await Audio.Of("Welcome back.")
    .Voice("coral").Format("mp3").Instructions("Speak warmly.")
    .Generate();
await audio.StoreAs("welcome.mp3");

var transcript = await Transcription.FromStorage("meeting.wav")
    .Language("en").Generate();
var embeddings = await Embeddings.For(["first text", "second text"])
    .Dimensions(1536).Generate();
var ranked = await Reranking.Of(documents).Limit(3)
    .Rerank("installation", provider: "cohere");

Console.WriteLine(transcript.Text);
Console.WriteLine(embeddings.Embeddings[0].Length);
Console.WriteLine(ranked.First().Document);
```

Responses expose `Images`/`FirstImage()`, `Audio`, `Text`, `Embeddings`, or `Results`, as appropriate. All generation responses also have `Value`, `Provider`, `Model`, and nullable `Usage`.

Image builders support `Square`, `Portrait`, `Landscape`, `Size`, `Count`, and `Quality`. Audio builders support `Voice`, `Format`, and `Instructions`. Transcription accepts `FromPath`, `FromStorage`, `FromUpload`, or `FromBytes(bytes, filename)`. Embeddings are returned in input order, with counts, indexes, dimensions, and finite values checked. Reranking preserves the original document and index beside its score.

All generation builders support `Timeout(seconds)` for a deadline covering input loading and generation. Caller cancellation also propagates. Use the `Generate(AiOptions)` / `Rerank(query, AiOptions)` overloads for failover.

Image and audio responses provide `Store()` with a generated filename and `StoreAs(path, disk)` using DotBlaze's [filesystem](filesystem.md). Image storage requires inline `Data`; provider URLs must be downloaded explicitly.

### Reference images and speaker transcripts

Reference images use the same inline `DataContent` type as chat:

```csharp
var reference = new DataContent(await File.ReadAllBytesAsync("photo.png"), "image/png");
var edited = await Image.Of("Make the background blue.")
    .Attachments(reference).Generate(provider: "openai");
await edited.Store();

var meeting = await Transcription.FromStorage("meeting.wav").Diarize()
    .Generate(provider: "openai", model: "gpt-4o-transcribe-diarize");
foreach (var segment in meeting.Segments)
    Console.WriteLine($"{segment.Start:F1}-{segment.End:F1} {segment.Speaker}: {segment.Text}");
```

OpenAI reference images use multipart `images/edits`; PNG, JPEG, and WebP are accepted. `Diarize` uses `diarized_json` and automatic chunking, retains the plain `Text`, and adds speaker/start/end segments. A configured transcription model overrides the built-in default, so select a diarization-capable model explicitly when configuration normally uses Whisper. OpenAI-compatible endpoints must implement these operations; Gemini does not implement speaker diarization.

### Native Gemini media

```csharp
var image = await Image.Of("A mountain").Landscape().Generate(provider: "gemini");
var edited = await Image.Of("Make the background blue.").Attachments(reference)
    .Generate(provider: "gemini");
var speech = await Audio.Of("Welcome.").Voice("Kore").Format("wav")
    .Generate(provider: "gemini");
var text = await Transcription.FromStorage("meeting.wav").Generate(provider: "gemini");
```

Use a `gemini` driver provider configured with models supporting `generateContent` for the respective operation. Images support square/portrait/landscape aspect ratios, one image request, and automatic quality. Speech supports `pcm` or `wav` (set the format explicitly); WAV includes a header matching the returned PCM sample rate. The default voice maps to Kore. MP3 encoding and image quality levels are rejected rather than silently ignored.

### Multimodal embeddings and caching

Each content group produces one vector, retaining input order:

```csharp
var vectors = await Embeddings.ForContents(
[
    [new TextContent("A cat"), reference],
    [new TextContent("A dog")],
]).Dimensions(768).Cache(TimeSpan.FromHours(1))
  .Generate(provider: "gemini", model: "gemini-embedding-2");

// One vector for one combined text/image input:
var single = await Embeddings.ForContent(new TextContent("A cat"), reference)
    .Generate(provider: "gemini", model: "gemini-embedding-2");
```

Text, inline media, and provider-readable media URIs are accepted by multimodal Gemini models, within the model's input limits. OpenAI embeddings remain text-only. Returned vector counts, dimensions, and finite values are checked.

Both text and multimodal embedding builders support `Cache(duration, store: "redis")`; omitting `store` uses DotBlaze's default cache. Cache keys hash the provider configuration/account, model, dimensions, and inputs. Cache hits set `Cached = true`, have no billable `Usage`, and do not emit a provider usage event. Use a shared cache store when results should be reused across workers. Strict AI fakes bypass the real manager/cache pipeline.

<a name="files"></a>

## Files and Vector Stores

```csharp
var file = await Files.Document.FromString("The refund period is 30 days.")
    .As("notes.txt").Put(provider: "openai");
var store = await Stores.Create("Knowledge", provider: "openai");
await store.Add(file.Id);

var status = await Stores.Get(store.Id, provider: "openai");
if (status.Ready)
{
    var matches = await status.Search("refund policy");
}

await store.Remove(file.Id);
await file.Delete();
await store.Delete();
```

Indexing is asynchronous at the provider: inspect store status before searching. Each match includes its file ID, filename, text, and score.

`Files.Document` supports `FromPath`, `FromStorage`, `FromUpload`, `FromBytes`, and `FromString`. Use `As(filename)` and `Purpose(value)` before `Put()`. Retrieve an existing file with `Files.Document.FromId(id).Get(provider: ...)`, or call `Download` / `Delete` on that reference.

`store.Add(Files.Document.FromPath("manual.pdf"))` uploads and attaches a document using the store's provider. Removing a file from a store does not delete the upload unless you pass `deleteFile: true`.

Store and uploaded-file instances retain their provider for subsequent operations. When starting from a remote ID, supply the provider/account that created it.

Attach file metadata and filter search results on the provider:

```csharp
await store.Add(file.Id, attributes: new Dictionary<string, object> { ["tenant"] = "a", ["year"] = 2026 });
var matches = await store.Search("refund policy", filter: new VectorSearchFilter("tenant", "a"));
```

Filters support `eq`, `ne`, `gt`, `gte`, `lt`, and `lte`. Metadata values are numbers, booleans, or strings up to 512 characters, with at most 16 file attributes. Filters are sent as provider-side `filters`, not applied after retrieval. The same `ToProviderFilter()` representation can be used with `HostedFileSearchTool`.

<a name="queues"></a>

## Queues and Broadcasting

```csharp
await SalesCoach.Make()
    .Queue("Review the latest transcript...", provider: "openai")
    .OnQueue("ai");

await SalesCoach.Make()
    .ForUser("12")
    .BroadcastOnQueue("Review the latest transcript...", new PrivateChannel("users.12"))
    .OnQueue("ai");
```

The existing [queue](queues.md) serializes instructions, explicit history, provider options, and conversation identity; the worker constructs a fresh agent from DI. Use `Continue` before queueing to continue a conversation. Agent constructor state is not serialized: queue agents whose constructor dependencies can be resolved by the worker. Declare queued tools in `Tools()`; runtime tool overrides are rejected because tool delegates cannot be serialized.

`Queue` dispatches `AgentCompleted` when finished. `BroadcastOnQueue` sends `ai.update` for each streamed update, then `ai.completed` containing the conversation ID. Terminal job failure sends `ai.failed` with a generic message. These use DotBlaze's [broadcasting](broadcasting.md), including channel authorization and a backplane for separate workers. Handle completion through the event dispatcher; serialized PHP-style `Then`/`Catch` closures are not supported.

<a name="failover"></a>

## Failover and Usage

```csharp
var response = await Ai.Agent().Prompt("Summarize this...",
    new AiOptions("openai", Failover: [new AiProviderChoice("local", "llama3.2")]));
```

Failover handles connection errors, HTTP timeouts, and status codes 408, 429, and 5xx. Authentication errors, invalid requests, and caller cancellation propagate. Fallbacks use their own model configuration unless explicitly overridden.

Streams can fail over only before their first update, avoiding duplicate output or tool execution. Files and vector-store operations never fail over, because their IDs and mutations belong to one provider.

Usage is available on responses when supplied by the provider. Observe successful underlying requests with:

```csharp
Instrumentation.Listen<AiUsageRecorded>(usage =>
    Log.Info($"AI {usage.Provider}/{usage.Operation}: {usage.Usage?.TotalTokenCount} tokens"));
```

Events include model and duration; each tool-loop model call has its own event. They do not estimate monetary cost or automatically persist billing records.

<a name="testing"></a>

## Testing

Inside a DotBlaze service scope:

```csharp
SalesCoach.Fake("A scripted answer.");
var response = await SalesCoach.Make().Prompt("Help me.");
SalesCoach.AssertPrompted("Help me.");
SalesCoach.AssertPromptedTimes(1);
SalesCoach.AssertNotPrompted("Something else.");

Image.Fake(imageBytes);
await Image.Of("sunrise").Landscape().Generate();
Image.AssertGenerated(prompt => prompt.Prompt.Contains("sunrise") && prompt.Size == "1536x1024");

Embeddings.Fake((IReadOnlyList<float[]>)[new float[] { 0.1f, 0.2f }]);
var embeddings = await Embeddings.For(["hello"]).Dimensions(2).Generate();
Embeddings.AssertGenerated(prompt => prompt.Dimensions == 2);
```

Each named agent and feature has an independent fake. `Audio`, `Transcription`, `Embeddings`, and `Reranking` accept their typed responses in `Fake(...)`; `Classification.Fake(...)` accepts labels. Use `AssertGenerated` / `AssertNotGenerated` / `AssertNothingGenerated` for media, `AssertReranked` for reranking, and `AssertClassified` for classification.

`Files.Fake()` and `Stores.Fake()` return a recorder on which you script typed responses with `Respond(...)`. `Stores.Fake()` also installs a file fake. File assertions include `AssertStored` and `AssertDeleted`; store assertions include `AssertCreated`, `AssertDeleted`, and instance-level `AssertAdded` / `AssertRemoved`.

The returned `AiFake` also supports `Respond(ChatResponse)` for tool calls, `Respond(Func<AiChatInput, ChatResponse>)` to inspect chat input, and `RespondStream(...)`. Each scripted response is consumed once; all fakes are strict, including `Fake()` with no responses. Unscripted requests throw without network access.

`Ai.Fake(...)` fakes the whole SDK. `Calls` captures provider requests and `Prompts` captures agent invocations (one entry per prompt, including a tool loop). Fakes are isolated per async flow. For constructor-injected code, register an `AiFake` as `IAi` in the test container.

<a name="complete-example"></a>

## Complete Example: Authenticated Assistant

Start with the [Blog application](examples.md#create-the-application), including `make:auth`. Install `DotBlaze.AI`, add the `AiConfig` from [configuration](#installation) using namespace `Blog.Configuration`, supply the selected provider's environment key, and run `dotblaze migrate`.

Use a namespace such as `Blog.Intelligence` for application code. If you use `Blog.Ai`, that namespace can shadow the `Ai` facade in other `Blog.*` code; qualify calls as `global::DotBlaze.Ai.Agent()` in that case.

```csharp
// app/Intelligence/DocumentationAssistant.cs
using DotBlaze.ArtificialIntelligence;

namespace Blog.Intelligence;

public sealed class DocumentationAssistant : Agent<DocumentationAssistant>
{
    public override string Instructions { get; init; } =
        "Help the user understand their notes. State when information is missing.";
}
```

```csharp
// app/Http/Requests/AssistantRequest.cs
using DotBlaze;
using FluentValidation;

namespace Blog.Requests;

public class AssistantRequest : FormRequest<AssistantRequest>
{
    public string Prompt { get; set; } = "";
    public string? ConversationId { get; set; }
    public override void Rules(RuleSet<AssistantRequest> rules)
    {
        rules.Field(value => value.Prompt).NotEmpty().MaximumLength(4000);
        rules.Field(value => value.ConversationId).MaximumLength(200);
    }
}
```

```csharp
// app/Http/Controllers/AssistantController.cs
using Blog.Intelligence;
using Blog.Requests;
using DotBlaze;
using Microsoft.AspNetCore.Mvc;

namespace Blog.Controllers;

public class AssistantController : BaseController
{
    public IActionResult Create() => View();

    public async Task<IActionResult> Store(AssistantRequest request)
    {
        var owner = $"{Auth.Id()}";
        var conversation = string.IsNullOrWhiteSpace(request.ConversationId)
            ? null : request.ConversationId;
        try
        {
            var response = await DocumentationAssistant.Make()
                .ContinueOrStart(conversation, owner)
                .Prompt(request.Prompt, cancellationToken: HttpContext.RequestAborted);
            return Json(new { response.Text, response.ConversationId });
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { message = "Conversation not found." });
        }
    }
}
```

Inside the existing `Web.Map()`:

```csharp
Route.Get<Blog.Controllers.AssistantController>("/assistant", c => c.Create)
    .Name("assistant.create").Middleware("auth");
Route.Post<Blog.Controllers.AssistantController>("/assistant", c => c.Store)
    .Name("assistant.store").Middleware("auth", "throttle:10,1,assistant");
```

```html
<!-- resources/views/assistant/Create.blade.html -->
@extends('layouts.app')
@section('content')
    <form method="post" action="{{ Route('assistant.store') }}">
        @csrf
        <label for="prompt">Your question</label>
        <textarea id="prompt" name="Prompt" maxlength="4000" required>{{ Old('Prompt') }}</textarea>
        <p role="alert">{{ Error('Prompt') }}</p>
        <label for="conversation">Conversation ID (empty starts a conversation)</label>
        <input id="conversation" name="ConversationId" maxlength="200" />
        <button type="submit">Ask assistant</button>
    </form>
@endsection
```

Run `dotblaze serve`, sign in, and visit `/assistant`. Submitting returns JSON with `text` and `conversationId`. Copy that ID into a later request to continue. A different user's conversation returns 404 before generation. Use the authenticated user's numeric ID; never accept a user ID from the form.

Provider text varies. Invalid credentials, network failures, and invalid provider responses are real errors; this example lets the framework report them rather than returning a fabricated successful answer. For streaming, add this **independent-prompt** action to the same controller:

```csharp
public async Task Stream(AssistantRequest request)
{
    var updates = DocumentationAssistant.Make().Stream(
        request.Prompt, cancellationToken: HttpContext.RequestAborted);
    await Microsoft.AspNetCore.Http.TypedResults.ServerSentEvents(updates)
        .ExecuteAsync(HttpContext);
}
```

Register it inside `Web.Map()`:

```csharp
Route.Post<Blog.Controllers.AssistantController>("/assistant/stream", c => c.Stream)
    .Name("assistant.stream").Middleware("auth", "throttle:10,1,assistant");
```

A fetch client must send the form token and consume the `text/event-stream` response; cancelling that request propagates to generation. This action does not use `ConversationId`. Remembered streams require full enumeration before the completed turn is stored.

For queued agents, declare tools on the agent class, dispatch onto an explicit queue, and run `dotblaze queue:work --connection=database --queue=ai`. A separate worker needs the same provider configuration and database; broadcasts also need the backplane described in [broadcasting](broadcasting.md).

<a name="offline-example"></a>

## Complete Offline Self-Check

After adding the assistant class above, this command needs neither an API key nor a migrated conversation table. It checks text and typed structured output with strict scripted responses:

```csharp
// app/Commands/AiDemo.cs
using Blog.Intelligence;
using DotBlaze;

namespace Blog.Commands;

public record DocumentationSummary(string Topic, int Steps);

public class AiDemo : Command
{
    public override string Signature => "demo:ai";
    public override async Task<int> Handle()
    {
        DocumentationAssistant.Fake(
            "Read the installation guide.",
            """{"Topic":"Installation","Steps":3}""");
        var text = await DocumentationAssistant.Make().Prompt("Where should I start?");
        var summary = await DocumentationAssistant.Make()
            .Structured<DocumentationSummary>("Summarize the installation steps.");
        if (text.Text != "Read the installation guide." ||
            summary.Value.Topic != "Installation" || summary.Value.Steps != 3)
            throw new InvalidOperationException("AI response self-check failed.");
        DocumentationAssistant.AssertPrompted("Where should I start?");
        DocumentationAssistant.AssertPromptedTimes(2);
        Line($"{summary.Value.Topic}: {summary.Value.Steps} steps");
        return 0;
    }
}
```

Run `dotblaze demo:ai`. Expected: `Installation: 3 steps`. A third unscripted prompt throws rather than reaching a provider. This verifies application wiring and deserialization, not the accuracy of a real model. See [tool-call testing](#testing-tool-calls) for scripted tool calls and results, and [`AiFluentTest.cs`](../tests/DotBlaze.Tests/AiFluentTest.cs) for executable coverage of the fluent API.
