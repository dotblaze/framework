# Compare With Laravel

- [Introduction](#introduction)
- [Feature Comparison](#feature-comparison)
- [AI SDK Comparison](#ai-sdk-comparison)
- [Only in DotBlaze](#only-in-dotblaze)
- [Complete Translation Example](#complete-translation-example)

<a name="introduction"></a>

## Introduction

DotBlaze follows Laravel's structure, so its concepts, facades, and most method names carry over. The table below shows the same task in both frameworks. The [roadmap](roadmap.md#not-built-yet) lists Laravel features that are not built yet.

<a name="feature-comparison"></a>

## Feature Comparison

| Feature | Laravel | DotBlaze |
|---|---|---|
| [Console Commands](console.md) | `php artisan migrate` | `dotblaze migrate` |
| [Authentication](authentication.md) | `Auth::login($user)` | `await Auth.Login(user)` |
| [Several Guards](authentication.md#several-guards) | `Auth::guard('admin')->user()`, `auth:admin` | `Auth.Guard("admin").User<Admin>()`, `auth:admin` |
| [Authorization](authorization.md) | `Gate::authorize('update', $post)` | `await Gate.Authorize("update", post)` |
| [Cache](cache.md) | `Cache::put('key', 'value', 60)` | `await Cache.Put("key", "value", TimeSpan.FromMinutes(1))` |
| [Cache Tags](cache.md#cache-tags) | `Cache::tags(['posts'])->flush()` | `await Cache.Tags("posts").Flush()` |
| [Cache Failover](cache.md#cache-failover) | `'driver' => 'failover'` | `driver = "failover"` |
| [Collections](collections.md) | `collect([1, 2, 3])->map(...)` | `Collect(new[] { 1, 2, 3 }).Map(...)` |
| [Config](configuration.md) | `config('app.name')` | `Config.Get<string>("app.name")` |
| [Cookies](cookies.md) | `Cookie::queue('theme', 'dark')` | `Cookie.Queue("theme", "dark")` |
| [Context](context.md) | `Context::add('request_id', $id)` | `Context.Add("request_id", id)` |
| [Dates](dates.md) | `Date::now()` | `Date.Now`, `Date.Freeze(instant)` |
| [Error Handling](errors.md) | `->withExceptions(fn ($e) => $e->report(...))`, `abort(404)` | `Exceptions.Report<T>(...)`, `Abort(404)` |
| [Encryption](encryption.md) | `Crypt::encryptString('text')`, `APP_KEY`, `php artisan key:generate` | `Crypt.Encrypt("text")`, `APP_KEY`, `dotblaze key:generate` |
| [CSRF Protection](csrf.md) | `@csrf`, `419 Page Expired`, origin check | `@csrf`, `419 Page Expired`, origin check |
| [Database](database.md) | `DB::table('users')->get()` | `await DB.Table("users").Get()` |
| [Read and Write Connections](database.md#read-and-write-connections) | `'read' => [...], 'write' => [...], 'sticky' => true` | `read = new { ... }, write = new { ... }, sticky = true` |
| [Email Verification](verification.md) | `MustVerifyEmail` | `IMustVerifyEmail` |
| [Events](events.md) | `OrderShipped::dispatch($order)` | `await Event.Dispatch(new OrderShipped(order))` |
| [Framework Events](events.md#framework-events) | `DB::listen(fn ($query) => ...)` | `Instrumentation.Listen<QueryExecuted>(q => ...)` |
| [File Storage](filesystem.md) | `Storage::put('file.txt', 'content')` | `await Storage.Put("file.txt", "content")` |
| [Hashing](hashing.md) | `Hash::make('password')` | `Hash.Make("password")` |
| [Helpers](helpers.md) | `Str::slug('Hello World')` | `Str.Slug("Hello World")` |
| [HTTP Client](http-client.md) | `Http::get('https://example.com')` | `await Http.Get("https://example.com")` |
| [Concurrent Requests](http-client.md#concurrent-requests) | `Http::pool(fn ($pool) => [$pool->get($url)])` | `await Http.Pool(pool => [pool.Get(url)])` |
| [Live Components](live.md) (Livewire) | `<livewire:counter />` | `<live:counter />` |
| [Persistent Middleware](live.md#persistent-middleware) | `Livewire::addPersistentMiddleware([...])` | Automatic for every route middleware and `.Can` check |
| [Logging](logging.md) | `Log::info('message')` | `Log.Info("message")` |
| [Mail](mail.md) | `Mail::to($user)->send(new OrderShipped($order))` | `await Mail.To(user).Send(new OrderShipped { Order = order })` |
| [Middleware](middleware.md) | `Route::middleware('auth')` | `.Middleware("auth")` |
| [Middleware Parameters](middleware.md#middleware-parameters) | `->middleware('role:admin,editor')` | `.Middleware("role:admin,editor")` |
| [Middleware Groups](middleware.md#middleware-groups) | `web` / `api` groups | `web` (default) / `api` groups, `Route.MiddlewareGroup(...)` |
| [Excluding Middleware](middleware.md#excluding-middleware) | `->withoutMiddleware('csrf')` | `.WithoutMiddleware("csrf")` |
| [Throttling](middleware.md#throttling-requests) | `->middleware('throttle:60,1')`, `RateLimiter::for('api', ...)` | `.Middleware("throttle:60,1")`, `RateLimiter.For("api", ...)` |
| [Trim Strings](middleware.md#trim-strings) | `TrimStrings` | `trim-strings` (in `web` and `api`) |
| [Migrations](migrations.md) | `Schema::create('posts', ...)` | `Schema.Create("posts", t => ...)` |
| [Mocking](mocking.md) | `Mail::fake()` | `Mail.Fake()` |
| [Models](models.md) (Eloquent) | `User::find(1)` | `await User.Find(1)` |
| [Pruning Models](models.md#pruning-models) | `Prunable`, `MassPrunable` | `IPrunable<T>`, `IMassPrunable<T>` |
| [Encrypted Casts](models-mutators.md#encrypted-casting) | `'encrypted', 'encrypted:array'` | `Cast(typeof(Encrypted))`, `Cast(typeof(Encrypted<T>))` |
| [Find or Create](models.md#finding-or-creating) | `User::firstOrCreate([...], [...])` | `await User.FirstOrCreate(new { ... }, new { ... })` |
| [Pessimistic Locking](queries.md#pessimistic-locking) | `User::lockForUpdate()->find(1)` | `await User.Query().LockForUpdate().Find(1)` |
| [Global Model Scopes](models.md#global-scopes) | `Post::addGlobalScope(...)` | `Post.AddGlobalScope("published", p => p.Published)` |
| [Relationship Aggregates](models-relationships.md#relationship-aggregates) | `Author::withCount('books')->get()` | `await Author.Query().WithCount(a => a.Books).Get()` |
| [Pivot Operations](models-relationships.md#updating-many-to-many-relationships) | `$book->tags()->sync($ids)` | `await book.ManyToMany(b => b.Tags).Sync(ids)` |
| [Polymorphic Relations](models-relationships.md#polymorphic) | `Relation::morphMap([...])`, `$comment->commentable` | `Model.MorphMap<Post>("post")`, `await Model.MorphTo(type, id)` |
| [Quiet Saves](models.md#updates) | `$post->saveQuietly()` | `await post.SaveQuietly()` |
| [Per-Instance JSON](models-serialization.md#per-instance) | `$user->makeHidden('email')` | `user.MakeHidden("Email")` |
| [Notifications](notifications.md) | `$user->notify(new InvoicePaid($invoice))` | `await user.Notify(new InvoicePaid { Invoice = invoice })` |
| [Pagination](pagination.md) | `Post::paginate(10)` | `await Post.Query().Paginate(10)` |
| [Password Reset](passwords.md) | `Password::sendResetLink($credentials)` | `await Password.SendResetLink(...)` |
| [Queues](queues.md) | `SendEmail::dispatch()` | `await new SendEmail { ... }.Dispatch()` |
| [Queue Routing](queues.md#queue-routing) | `Queue::route(ProcessPodcast::class, queue: 'podcasts')` | `Queue.Route<ProcessPodcast>(queue: "podcasts")` |
| [JSON:API Resources](json-api.md) | `class PostResource extends JsonApiResource` | `class PostResource : JsonApiResource<Post>` |
| [Rate Limiting](rate-limiting.md) | `RateLimiter::tooManyAttempts($key, 5)` | `await RateLimiter.TooManyAttempts(key, 5)` |
| [Redis](redis.md) | `Redis::get('key')` | `await Redis.Connection().StringGetAsync("key")` |
| [Responses](responses.md) | `return back()->with('status', '...')` | `return Back().With("status", "...")` |
| [Routing](routing.md) | `Route::get('/', [HomeController::class, 'index'])` | `Route.Get<HomeController>("/", c => c.Index)` |
| [Seeding](seeding.md) | `$this->call(UserSeeder::class)` | `await Call<UserSeeder>()` |
| [Testing](http-tests.md) | `$this->get('/posts')->assertOk()` | `(await client.Get("/posts")).AssertOk()` |
| [URL Generation](urls.md) | `URL::signedRoute('unsubscribe', ...)` | `URL.SignedRoute("unsubscribe", ...)` |
| [Validation](validation.md) | `FormRequest` | `FormRequest<TSelf>` |
| [Standalone Validation](validation.md#standalone-validation) | `Validator::make($input, $rules)` | `await Validator.Validate(input, rules => ...)` |
| [Views](views.md) | `view('welcome')` | `View("welcome")` (Blade) |
| [Blade Templates](blade.md) | `@foreach ($posts as $post) {{ $post->title }} @endforeach` | `@foreach (var post in Model.Posts) {{ post.Title }} @endforeach` |
| [Rendering Blade Strings](blade.md#rendering-templates-from-strings) | `Blade::render($template, ['user' => $user])` | `BladeTemplate.Compile(template).Render(new { user })` (sandboxed) |
| [API Tokens](api-tokens.md) (Sanctum) | `$user->createToken('api')` | `await user.CreateToken("api")` |
| [Broadcasting](broadcasting.md) | `broadcast(new OrderShipped($order))->toOthers()` | `await Broadcast.Send(new OrderShipped(order)).ToOthers()` |
| [Private & Presence Channels](broadcasting.md#authorizing-channels) | `Broadcast::channel('orders.{id}', ...)` | `Broadcast.Channel("orders.{id}", ...)` |
| [Components](views.md#components) (Blade) | `<x-alert type="error" />` | `<x-alert type="error" />` |
| [Cursor Pagination](pagination.md#cursor-pagination) | `Post::cursorPaginate(15)` | `await Post.Query().CursorPaginate(p => p.Id)` |
| [Database Cache Store](cache.md) | `'driver' => 'database'` | `driver = "database"` |
| [Job Chaining & Batching](queues.md#job-chaining) | `Bus::chain([...])->dispatch()` | `await Bus.Chain(...).Dispatch()` |
| [Job Middleware](queues.md#job-middleware) | `new WithoutOverlapping($id)` | `new WithoutOverlapping(id)` |
| [Unique Jobs](queues.md#unique-jobs) | `ShouldBeUnique` | `IShouldBeUnique` |
| [Localization](localization.md) | `__('messages.welcome')` | `__("messages.welcome")` |
| [Maintenance Mode](configuration.md#maintenance-mode) | `php artisan down --secret=...` | `dotblaze down --secret=...` |
| [Model Factories](models-factories.md) | `User::factory()->count(10)->create()` | `await User.Factory().Count(10).CreateMany()` |
| [Observers](models.md#observers) | `User::observe(UserObserver::class)` | `User.Observe<UserObserver>()` or `[ObservedBy(...)]` |
| [Package Development](packages.md) | `$this->loadViewsFrom($path, 'courier')` | `[assembly: DotBlazePackage]`, `View("courier::welcome")` |
| [Password Confirmation](authentication.md#password-confirmation) | `->middleware('password.confirm')` | `.Middleware("password.confirm")` |
| [Processes](processes.md) | `Process::run('ls -la')` | `await Process.Run("ls -la")` |
| [Pipelines](pipelines.md) | `Pipeline::send($value)->through([...])->thenReturn()` | `await Pipeline.Send(value).Through(...).ThenReturn()` |
| [Calling Commands](console.md#calling-other-commands) | `Artisan::call('route:list')` | `await Artisan.Call("route:list")` |
| [Images](images.md) | `Image` | `Image.Read(bytes).Resize(1200, 800)` (`DotBlaze.Image`) |
| [AI SDK](ai-sdk.md) | `agent()->prompt('...')` | `await Ai.Agent().Prompt("...")` (`DotBlaze.AI`; see the provider matrix) |
| [Precognition](precognition.md) | `HandlePrecognitiveRequests::class` | `.Middleware("precognitive")` |
| [Wayfinder](wayfinder.md) | `php artisan wayfinder:generate` | `dotblaze wayfinder:generate` |
| [Sail](sail.md) | `php artisan sail:install`, `sail up` | `dotblaze sail:install`, `dotblaze sail up` |
| [Dusk](dusk.md) | `$this->browse(...)` | `await app.Browse(...)` |
| [Boost](boost.md) | `php artisan boost:install` | `dotblaze boost:install` |
| [Vite](vite.md) | `@vite('resources/js/app.js')` | `{{ Vite.Assets("resources/js/app.js") }}` |
| [Session](session.md) | `session(['key' => 'value'])` | `await Session.Put("key", "value")` |
| [Social Login](socialite.md) (Socialite) | `Socialite::driver('github')->redirect()` | `await Socialite.Driver("github").Redirect()` |
| [Task Scheduling](scheduling.md) | `Schedule::command('emails:send')->daily()` | `Schedule.Command("emails:send").Daily()` |
| [Testing Helpers](http-tests.md) | `$this->actingAs($user)->post(...)->assertRedirect()` | `(await client.ActingAs(user).Post(...)).AssertRedirect()` |
| [Tinker](console.md#tinker) | `php artisan tinker` | `dotblaze tinker` |
| [Two-Factor Authentication](two-factor.md) (Fortify) | `TwoFactorAuthenticatable` | `ITwoFactorAuthenticatable`, `TwoFactor.Enable(user)` |
| [Passkeys](passkeys.md) (Fortify) | `Features::passkeys()`, `PasskeyUser` | `Passkeys.Routes()`, `IPasskeyUser` |
| [ULIDs](helpers.md) | `Str::ulid()` | `Str.Ulid()` |
| [Horizon](horizon.md) | `php artisan horizon`, `/horizon` | `dotblaze queue:manager`, `/horizon` (`DotBlaze.Horizon`) |
| [Telescope](telescope.md) | `/telescope`, `Telescope::filter(...)` | `/telescope`, `Telescope.Filter(...)` (`DotBlaze.Telescope`) |
| [Pulse](pulse.md) | `php artisan pulse:check`, `/pulse` | `dotblaze pulse:check`, `/pulse` (`DotBlaze.Pulse`) |
| [Scout](scout.md) | `Post::search('term')` | `await new Search<Post>(index, tenant, reload).Find("term")` (`DotBlaze.Scout`) |

<a name="ai-sdk-comparison"></a>

## AI SDK Comparison

`DotBlaze.AI` follows the Laravel AI SDK's concepts with C# types and asynchronous APIs. Provider/model support varies: this is an API correspondence, not a claim that every provider supports every operation. See the [provider matrix](ai-sdk.md#providers) for details.

| Feature | Laravel AI SDK | DotBlaze |
|---|---|---|
| [Named agents](ai-sdk.md#agents) | `SalesCoach::make()->prompt('...')` | `await SalesCoach.Make().Prompt("...")` |
| [Agent configuration](ai-sdk.md#agent-configuration) | Provider, model, temperature, token/step limits, timeout, cheapest/smartest attributes | `[Provider]`, `[Model]`, `[Temperature]`, `[MaxTokens]`, `[MaxSteps]`, `[Timeout]`, `[UseCheapestModel]`, `[UseSmartestModel]` |
| [Conversations](ai-sdk.md#conversations) | Remember and continue conversations | `ForUser(...)`, `Continue(...)`, owner-scoped listing, pagination, and deletion |
| [Structured output](ai-sdk.md#structured-output) | Agent output schemas | `Structured<T>()`, JSON Schema and recursive data-annotation validation |
| [Classification](ai-sdk.md#structured-output) | Boolean, choice, and score questions | `Classification.Of(...).Boolean(...)`, `.Choice(...)`, `.Score(...)`, plus label classification |
| [Tools and MCP clients](ai-sdk.md#tools) | Agent tools and external MCP tools | `Tools()`, `AIFunctionFactory.Create(...)`, MCP `AIFunction` integration |
| [Provider-hosted tools](ai-sdk.md#provider-tools) | Web search, web fetch, file search | `HostedWebSearchTool`, `HostedWebFetchTool`, `HostedFileSearchTool`; also hosted code execution where supported |
| [Similarity search](ai-sdk.md#similarity-search-tool) | `SimilaritySearch::usingModel(...)` | `SimilaritySearch.UsingModel<T>(...)`, `.UsingTable(...)`, or a custom search function |
| [Database vector search](ai-sdk.md#vector-search) | `whereVectorSimilarTo(...)` with pgvector | `WhereVectorSimilarTo(...)`, vector distance selection/ordering, pgvector columns/indexes |
| [Middleware](ai-sdk.md#agent-middleware) | Agent prompt middleware | `Middleware()` with `DelegatingChatClient` wrappers |
| [Streaming](ai-sdk.md#streaming) | Streamed responses and Vercel data protocol | `Stream(...)`, `UsingVercelDataProtocol()`, `UsingAgentUserInteractionProtocol()` |
| [Images](ai-sdk.md#generation) | `Image::of(...)->generate()` | `Image.Of(...).Generate()`, including reference-image edits |
| [Audio and transcription](ai-sdk.md#generation) | Speech generation and transcription | `Audio.Of(...)`, `Transcription.FromStorage(...)`, speaker diarization |
| [Embeddings and reranking](ai-sdk.md#generation) | Embeddings, caching, reranking | `Embeddings.For(...)`, `.Cache(...)`, multimodal inputs, `Reranking.Of(...)` |
| [Files and vector stores](ai-sdk.md#files) | Uploaded documents and hosted retrieval stores | `Files.Document.FromPath(...).Put()`, `Stores.Create(...)`, metadata-filtered search |
| [Queue and broadcast](ai-sdk.md#queues) | Queue/broadcast agent responses | `Queue(...)`, `BroadcastOnQueue(...)`, `QueueStructured<T>(...)`, `QueueClassify(...)` |
| [Completion callbacks](ai-sdk.md#queues) | `then(...)` / `catch(...)` | Stream callbacks; serializable queue handler classes with `Then<THandler>()` / `Catch<THandler>()` |
| [Lifecycle events](ai-sdk.md#events) | Prompt, tool, and generation events | `Event.Listen<AgentPrompted>(...)`, tool events, generation events |
| [Fakes](ai-sdk.md#testing) | Agent and generation fakes | `SalesCoach.Fake(...)`, per-feature fakes, prompt/generation assertions |
| [Generators](console.md) | `make:agent`, `make:tool` | `dotblaze make:agent`, `dotblaze make:tool` |

Additional capabilities documented in DotBlaze include estimated context-token budgets with optional summarization, provider-specific reasoning controls, and OpenAI remote history/background polling and stream resumption through `Ai.Chat()`. These do not imply identical Laravel APIs. Queue callbacks use handler classes rather than serialized closures; classification probabilities are model estimates, not calibrated confidence. MCP servers are in a separate package, [`DotBlaze.Mcp`](mcp.md); agents can also use the tools of external MCP servers.

<a name="only-in-dotblaze"></a>

## Only in DotBlaze

| Feature | Laravel | DotBlaze |
|---|---|---|
| [Schema Check](console.md) | Not built in | `dotblaze db:check` compares models with the database |
| Static Typing | Not built in | Routes, controllers, and models are checked by the C# compiler |

<a name="complete-translation-example"></a>

## Complete Translation Example

For the complete model, request, policy, route, and view behind a controller action, follow [the blog walkthrough](examples.md). This is its update operation:

```csharp
// Method in Blog.Controllers.PostController from the walkthrough.
public async Task<IActionResult> Update(Post post, PostRequest request)
{
    await Authorize("update", post);
    await post.Update(new { request.Title, request.Body });
    return RedirectRoute("posts.show", new { post = post.Id })
        .With("status", "Post updated.");
}
```

| Laravel concept | What to implement in this example |
|---|---|
| Route model binding | `{post}` and `Post post` must have matching names. |
| Form request | A typed `PostRequest : FormRequest<PostRequest>` with `Rules`. |
| `$fillable` | `[Fillable]` on `Title` and `Body`. |
| Policy | `PostPolicy : Policy<Post>` with `Update(User, Post)`. |
| `redirect()->route()->with()` | `RedirectRoute(...).With(...)`. |
| `@csrf` and `@method('PUT')` | The same Blade directives. |

Compile-time types replace PHP's dynamic properties; `Task` methods must be awaited. The walkthrough's test checks both the successful update and a different user's forbidden update, so copying the syntax also preserves the authorization behavior.
