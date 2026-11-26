# Compare With Laravel

- [Introduction](#introduction)
- [Feature Comparison](#feature-comparison)
- [Only in DotBlaze](#only-in-dotblaze)

<a name="introduction"></a>

## Introduction

DotBlaze follows Laravel's structure, so its concepts, facades, and most method names carry over. The table below shows the same task in both frameworks. Features marked **Not Yet** are not built in DotBlaze; the [roadmap](roadmap.md) lists what is planned.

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
| [Encryption](encryption.md) | `Crypt::encryptString('text')` | `Crypt.Encrypt("text")` |
| [CSRF Protection](csrf.md) | `@csrf`, `419 Page Expired` | `@Csrf()`, `419 Page Expired` |
| [Database](database.md) | `DB::table('users')->get()` | `await DB.Table("users").Get()` |
| [Email Verification](verification.md) | `MustVerifyEmail` | `IMustVerifyEmail` |
| [Events](events.md) | `OrderShipped::dispatch($order)` | `await Event.Dispatch(new OrderShipped(order))` |
| [File Storage](filesystem.md) | `Storage::put('file.txt', 'content')` | `await Storage.Put("file.txt", "content")` |
| [Hashing](hashing.md) | `Hash::make('password')` | `Hash.Make("password")` |
| [Helpers](helpers.md) | `Str::slug('Hello World')` | `Str.Slug("Hello World")` |
| [HTTP Client](http-client.md) | `Http::get('https://example.com')` | `await Http.Get("https://example.com")` |
| [Live Components](live.md) (Livewire) | `<livewire:counter />` | `@(await Live.Render<Counter>())` |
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
| [Notifications](notifications.md) | `$user->notify(new InvoicePaid($invoice))` | `await user.Notify(new InvoicePaid { Invoice = invoice })` |
| [Pagination](pagination.md) | `Post::paginate(10)` | `await Post.Query().Paginate(10)` |
| [Password Reset](passwords.md) | `Password::sendResetLink($credentials)` | `await Password.SendResetLink(...)` |
| [Queues](queues.md) | `SendEmail::dispatch()` | `await new SendEmail { ... }.Dispatch()` |
| [Rate Limiting](rate-limiting.md) | `RateLimiter::tooManyAttempts($key, 5)` | `await RateLimiter.TooManyAttempts(key, 5)` |
| [Redis](redis.md) | `Redis::get('key')` | `await Redis.Connection().StringGetAsync("key")` |
| [Responses](responses.md) | `return back()->with('status', '...')` | `return Back().With("status", "...")` |
| [Routing](routing.md) | `Route::get('/', [HomeController::class, 'index'])` | `Route.Get<HomeController>("/", c => c.Index)` |
| [Seeding](seeding.md) | `$this->call(UserSeeder::class)` | `await Call<UserSeeder>()` |
| [Testing](http-tests.md) | `$this->get('/posts')` | `await app.Browser().GetAsync("/posts")` |
| [URL Generation](urls.md) | `URL::signedRoute('unsubscribe', ...)` | `URL.SignedRoute("unsubscribe", ...)` |
| [Validation](validation.md) | `FormRequest` | `FormRequest<TSelf>` |
| [Views](views.md) (Blade) | `view('welcome')` | `View("welcome")` (Razor) |
| Broadcasting (events) | `broadcast(new OrderShipped($order))` | **Not Yet** (only [broadcast notifications](notifications.md#broadcast-notifications)) |
| Blade Components | `<x-alert type="error" />` | **Not Yet** (use Razor partials or view components) |
| Model Factories | `User::factory()->count(10)->create()` | **Not Yet** |
| Task Scheduling | `Schedule::command('emails:send')->daily()` | **Not Yet** |
| Localization | `__('messages.welcome')` | **Not Yet** |
| Session | `session(['key' => 'value'])` | **Not Yet** (flash data uses `TempData`) |
| Processes | `Process::run('ls -la')` | **Not Yet** |
| Job Chaining & Batching | `Bus::chain([...])->dispatch()` | **Not Yet** |
| Testing Helpers | `$this->actingAs($user)->post(...)->assertRedirect()` | **Not Yet** |
| API Tokens (Sanctum) | `$user->createToken('api')` | **Not Yet** |
| Social Login (Socialite) | `Socialite::driver('github')->redirect()` | **Not Yet** |
| Observers | `User::observe(UserObserver::class)` | **Not Yet** (use [model events](events.md#model-events)) |
| Tinker | `php artisan tinker` | **Not Yet** |
| Package Development | `$this->loadViewsFrom($path, 'courier')` | **Not Yet** |

<a name="only-in-dotblaze"></a>

## Only in DotBlaze

| Feature | Laravel | DotBlaze |
|---|---|---|
| [Schema Check](console.md) | Not built in | `dotblaze db:check` compares models with the database |
| [Shared Encryption Keys](redis.md#data-protection-keys) | One `APP_KEY` | Data Protection keys stored in Redis (`"keys_driver": "redis"`) |
| Static Typing | Not built in | Routes, controllers, and models are checked by the C# compiler |
