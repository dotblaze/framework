# Compare With Laravel

- [Introduction](#introduction)
- [Feature Comparison](#feature-comparison)
- [Only in DotBlaze](#only-in-dotblaze)
- [Complete Translation Example](#complete-translation-example)

<a name="introduction"></a>

## Introduction

DotBlaze follows Laravel's structure, so its concepts, facades, and most method names carry over. The table below shows the same task in both frameworks. Features marked **Not Yet** are not built in DotBlaze. The [roadmap](roadmap.md) lists what may come next.

<a name="feature-comparison"></a>

## Feature Comparison

| Feature | Laravel | DotBlaze |
|---|---|---|
| [Console Commands](console.md) | `php artisan migrate` | `dotblaze migrate` |
| [Authentication](authentication.md) | `Auth::login($user)` | `await Auth.Login(user)` |
| [Authorization](authorization.md) | `Gate::authorize('update', $post)` | `await Gate.Authorize("update", post)` |
| [Cache](cache.md) | `Cache::put('key', 'value', 60)` | `await Cache.Put("key", "value", TimeSpan.FromMinutes(1))` |
| [Collections](collections.md) | `collect([1, 2, 3])->map(...)` | `Collect(new[] { 1, 2, 3 }).Map(...)` |
| [Config](configuration.md) | `config('app.name')` | `Config.Get<string>("app.name")` |
| [Cookies](cookies.md) | `Cookie::queue('theme', 'dark')` | `Cookie.Queue("theme", "dark")` |
| [Context](context.md) | `Context::add('request_id', $id)` | `Context.Add("request_id", id)` |
| [Dates](dates.md) | `Date::now()` | `Date.Now`, `Date.Freeze(instant)` |
| [Error Handling](errors.md) | `->withExceptions(fn ($e) => $e->report(...))`, `abort(404)` | `Exceptions.Report<T>(...)`, `Abort(404)` |
| [Encryption](encryption.md) | `Crypt::encryptString('text')`, `APP_KEY`, `php artisan key:generate` | `Crypt.Encrypt("text")`, `APP_KEY`, `dotblaze key:generate` |
| [CSRF Protection](csrf.md) | `@csrf`, `419 Page Expired` | `@Csrf()`, `419 Page Expired` |
| [Database](database.md) | `DB::table('users')->get()` | `await DB.Table("users").Get()` |
| [Email Verification](verification.md) | `MustVerifyEmail` | `IMustVerifyEmail` |
| [Events](events.md) | `OrderShipped::dispatch($order)` | `await Event.Dispatch(new OrderShipped(order))` |
| [Framework Events](events.md#framework-events) | `DB::listen(fn ($query) => ...)` | `Instrumentation.Listen<QueryExecuted>(q => ...)` |
| [File Storage](filesystem.md) | `Storage::put('file.txt', 'content')` | `await Storage.Put("file.txt", "content")` |
| [Hashing](hashing.md) | `Hash::make('password')` | `Hash.Make("password")` |
| [Helpers](helpers.md) | `Str::slug('Hello World')` | `Str.Slug("Hello World")` |
| [HTTP Client](http-client.md) | `Http::get('https://example.com')` | `await Http.Get("https://example.com")` |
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
| [Find or Create](models.md#finding-or-creating) | `User::firstOrCreate([...], [...])` | `await User.FirstOrCreate(new { ... }, new { ... })` |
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
| [Rate Limiting](rate-limiting.md) | `RateLimiter::tooManyAttempts($key, 5)` | `await RateLimiter.TooManyAttempts(key, 5)` |
| [Redis](redis.md) | `Redis::get('key')` | `await Redis.Connection().StringGetAsync("key")` |
| [Responses](responses.md) | `return back()->with('status', '...')` | `return Back().With("status", "...")` |
| [Routing](routing.md) | `Route::get('/', [HomeController::class, 'index'])` | `Route.Get<HomeController>("/", c => c.Index)` |
| [Seeding](seeding.md) | `$this->call(UserSeeder::class)` | `await Call<UserSeeder>()` |
| [Testing](http-tests.md) | `$this->get('/posts')->assertOk()` | `(await client.Get("/posts")).AssertOk()` |
| [URL Generation](urls.md) | `URL::signedRoute('unsubscribe', ...)` | `URL.SignedRoute("unsubscribe", ...)` |
| [Validation](validation.md) | `FormRequest` | `FormRequest<TSelf>` |
| [Standalone Validation](validation.md#standalone-validation) | `Validator::make($input, $rules)` | `await Validator.Validate(input, rules => ...)` |
| [Views](views.md) | `view('welcome')` | `View("welcome")` (Blade or Razor) |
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
| [Vite](vite.md) | `@vite('resources/js/app.js')` | `@Vite.Assets("resources/js/app.js")` |
| [Session](session.md) | `session(['key' => 'value'])` | `await Session.Put("key", "value")` |
| [Social Login](socialite.md) (Socialite) | `Socialite::driver('github')->redirect()` | `await Socialite.Driver("github").Redirect()` |
| [Task Scheduling](scheduling.md) | `Schedule::command('emails:send')->daily()` | `Schedule.Command("emails:send").Daily()` |
| [Testing Helpers](http-tests.md) | `$this->actingAs($user)->post(...)->assertRedirect()` | `(await client.ActingAs(user).Post(...)).AssertRedirect()` |
| [Tinker](console.md#tinker) | `php artisan tinker` | `dotblaze tinker` |
| [Two-Factor Authentication](two-factor.md) (Fortify) | `TwoFactorAuthenticatable` | `ITwoFactorAuthenticatable`, `TwoFactor.Enable(user)` |
| [ULIDs](helpers.md) | `Str::ulid()` | `Str.Ulid()` |
| [Horizon](horizon.md) | `php artisan horizon`, `/horizon` | `dotblaze queue:manager`, `/horizon` (`DotBlaze.Horizon`) |
| [Telescope](telescope.md) | `/telescope`, `Telescope::filter(...)` | `/telescope`, `Telescope.Filter(...)` (`DotBlaze.Telescope`) |
| [Pulse](pulse.md) | `php artisan pulse:check`, `/pulse` | `dotblaze pulse:check`, `/pulse` (`DotBlaze.Pulse`) |
| Scout (full-text search) | `Post::search('term')` | **Not Yet** |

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
| `@csrf` and `@method('PUT')` | The same directives in Blade; `@Csrf()` and `@Method("PUT")` in Razor. |

Compile-time types replace PHP's dynamic properties; `Task` methods must be awaited. The walkthrough's test checks both the successful update and a different user's forbidden update, so copying the syntax also preserves the authorization behavior.
