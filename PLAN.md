# PLAN.md — Framework Web .NET Gaya Laravel

> Nama: **Rakit** (dari "merakit"). Namespace: `Rakit.*`, CLI: `rakit`

## 1. Visi

Framework full-stack di atas ASP.NET Core yang memberi pengalaman developer seperti Laravel:
konvensi folder yang jelas, facade, model gaya Eloquent, queue, notification, CLI ala Artisan,
dan komponen reaktif ala Livewire. Frontend default: Razor + Tailwind CSS + Alpine.js.

## 2. Prinsip Desain

1. **Pakai yang sudah ada di .NET, bungkus dengan gaya Laravel.** Jangan menulis ulang routing,
   DI, ORM, atau templating. Framework ini adalah lapisan API dan konvensi.
2. **Dua gaya didukung:** facade statis (gaya Laravel) dan constructor injection (gaya .NET).
   Facade hanyalah penerus ke service yang terdaftar di DI.
3. **Testable sejak hari pertama:** setiap facade punya `Fake()` (contoh: `Queue.Fake()`, `Mail.Fake()`).
4. **Driver-based:** database, queue, cache, mail, dan notification channel dipilih lewat config.
5. **Convention over configuration:** auto-discovery controller, job, notification, live component, dan command.

## 3. Tech Stack

| Kebutuhan | Dipakai |
|---|---|
| Runtime | .NET 10 (LTS) |
| HTTP, routing, middleware | ASP.NET Core MVC (controller) + endpoint routing |
| ORM | EF Core (Npgsql, Pomelo MySQL, SqlServer, Sqlite) |
| Migration | Gaya Laravel: file ditulis manual dengan `Schema` builder Rakit; DDL dihasilkan lewat `MigrationBuilder` EF per provider |
| View | Razor Views (`.cshtml`), View Components, Tag Helpers |
| Validasi | FluentValidation |
| Mail | MailKit |
| Realtime/broadcast | SignalR |
| Cache | `IDistributedCache` (memory, Redis) |
| CLI | System.CommandLine sebagai `dotnet tool` |
| Frontend | Tailwind CSS, Alpine.js, morphdom |
| Test | xUnit |

## 4. Struktur Solution

```
src/
  Rakit.Support/         # Str, Arr, Collection<T> (helper murni, tanpa dependensi)
  Rakit.Core/            # bootstrap, facade infra, Config, Log, Crypt, Event, service scope
  Rakit.Routing/         # Route facade di atas endpoint routing MVC
  Rakit.Database/        # Model<T>, query builder Eloquent-style, koneksi multi-DB
  Rakit.Queue/           # Job, IShouldQueue, driver (database, redis), worker
  Rakit.Notifications/   # Notification, channel (mail, database, broadcast)
  Rakit.Mail/            # Mailable di atas MailKit
  Rakit.Validation/      # integrasi FluentValidation + request validation
  Rakit.Auth/            # Auth, Hash, Gate, guard, policy, middleware auth/guest, make:auth
  Rakit.Http/            # Http client facade di atas IHttpClientFactory
  Rakit.Storage/         # Storage facade, disk local/S3
  Rakit.View/            # helper Razor, layout, komponen gaya Blade
  Rakit.Live/            # komponen reaktif ala Livewire (server + client JS)
  Rakit.Testing/         # Fake untuk tiap facade, helper HTTP test
  Rakit.Cli/             # dotnet tool "rakit" (make:*, migrate, queue:work, serve)
templates/
  rakit-app/             # dotnet new template (starter kit)
tests/
  Rakit.*.Tests/
samples/
  SampleApp/
```

### Struktur aplikasi yang dihasilkan template

```
app/
  Http/Controllers/
  Http/Middleware/
  Models/
  Jobs/
  Notifications/
  Mail/
  Live/                 # live components
  Providers/            # service provider ala Laravel
config/                 # app.json, database.json, queue.json, mail.json
database/migrations/
resources/views/
resources/css/  resources/js/
routes/web.cs  routes/api.cs
Program.cs
```

## 5. Arsitektur Inti

### 5.1 Bootstrap

```csharp
var app = Rakit.Application.Create(args);
app.Run();
```

`Application.Create` membangun `WebApplication`, memuat `config/*.json`, mendaftarkan semua modul,
menjalankan service provider aplikasi, dan me-load `routes/*.cs`.

### 5.2 Facade

- `ServiceScope` menyimpan `IServiceProvider` aktif di `AsyncLocal<IServiceProvider>`.
- Middleware mengisi scope per request dari `HttpContext.RequestServices`.
- Di luar request (worker queue, CLI, scheduler) framework membuat scope sendiri.
- Base class `Facade<TService>` me-resolve service dari scope aktif.
- `Facade<T>.Fake(instance)` menukar implementasi untuk test. Fake disimpan di `AsyncLocal`,
  bukan static global, agar test xUnit yang berjalan paralel tidak saling menimpa.

**Acceptance:** facade bekerja di controller, job, dan CLI; error jelas jika tidak ada scope aktif;
dua test paralel dengan `Queue.Fake()` tidak saling melihat job.

### 5.3 Service Provider

```csharp
public class AppServiceProvider : ServiceProvider {
    public override void Register(IServiceCollection services) { }
    public override void Boot(IApplicationBuilder app) { }
}
```

### 5.4 Daftar Facade & Helper

Ada dua jenis:
- **Facade**: meneruskan ke service di DI, punya `Fake()` untuk test, bisa diganti implementasinya.
- **Helper statis**: utilitas murni tanpa state dan tanpa DI (`Str`, `Arr`, `Collection`).
  Di Laravel juga begitu: `Str` dan `Arr` bukan facade.

| Facade / Helper | Di atas (.NET) | Fake |
|---|---|---|
| `Route` | endpoint routing MVC (`MapControllerRoute`) | – |
| `Http` | `IHttpClientFactory` + Polly (retry) | ✅ |
| `DB` | EF Core `DbContext`, `Database.SqlQuery` | – (pakai SQLite in-memory) |
| `Storage` | abstraksi `IFilesystem`; driver local, S3 (AWSSDK, kompatibel MinIO) | ✅ |
| `Auth` | cookie authentication ASP.NET Core | `ActingAs()` |
| `Hash` | bcrypt / PBKDF2 | – |
| `Gate` | `IAuthorizationService` + policy | ✅ |
| `Queue` | `Rakit.Queue` (driver sync, database, redis) | ✅ |
| `Event` | dispatcher in-process Rakit; listener bisa `IShouldQueue` | ✅ |
| `Mail` | MailKit | ✅ |
| `Notification` | `Rakit.Notifications` | ✅ |
| `Cache` | `IDistributedCache` (memory, Redis) | ✅ |
| `Schema` | `MigrationBuilder` EF (untuk file migration) | – |
| `Crypt` | ASP.NET Core Data Protection | – |
| `Config` | `IConfiguration` (`config/*.json` + env) | `Config.Set()` |
| `Log` | `ILogger` (Serilog opsional) | ✅ |
| `Str` | helper statis | – |
| `Arr` | helper statis | – |
| `Collection<T>` | pembungkus fluent di atas LINQ | – |

#### Route
```csharp
Route.Get<PostController>("/posts/{post}", c => c.Show).Name("posts.show");
Route.Middleware(["auth"]).Prefix("/admin").Group(() => Route.Resource<UserController>("/users"));
```

#### Http
```csharp
var res = await Http.WithToken(token).Timeout(10).Retry(3, 100)
                    .Get("https://api.example.com/users", new { page = 1 });
if (res.Successful()) { var users = res.Json<List<UserDto>>(); }
await Http.AsForm().Post(url, new { name = "Ali" });

// test
Http.Fake(new() { ["api.example.com/*"] = Http.Response(new { ok = true }, 200) });
Http.AssertSent(r => r.Url.Contains("/users"));
```

#### DB
```csharp
var rows = await DB.Select<UserRow>("select * from users where active = {0}", true);
await DB.Table("users").Where("active", true).Update(new { last_seen = DateTime.UtcNow });
await DB.Transaction(async () => { ... });
var report = DB.Connection("mysql");   // koneksi lain
```

#### Storage
```csharp
await Storage.Disk("s3").Put("avatars/1.jpg", stream);
var url  = Storage.Url("avatars/1.jpg");
var temp = Storage.TemporaryUrl("invoices/9.pdf", TimeSpan.FromMinutes(5));
var path = await request.File("avatar").Store("avatars", disk: "public");
bool ada = await Storage.Exists("avatars/1.jpg");
```
Config disk di `config/filesystems.json` (local, public, s3).

#### Auth
```csharp
if (await Auth.Attempt(new { email, password })) { ... }
var user = Auth.User<User>();  Auth.Check();  await Auth.Logout();
```

#### Gate
```csharp
Gate.Define("manage-users", (User u) => u.IsAdmin);
public class PostPolicy : Policy<Post> {
    public bool Update(User user, Post post) => user.Id == post.UserId;
}
if (Gate.Denies("update", post)) return Forbidden();
await Gate.Authorize("update", post);           // lempar 403
Route.Put("/posts/{post}", ...).Can("update", "post");
```
Di Razor: `@if (Can("update", post)) { ... }`.

#### Queue
```csharp
await new SendWelcomeEmail { User = user }.Dispatch();
await Queue.Push(new SendWelcomeEmail { User = user }, queue: "emails");
await Queue.Later(TimeSpan.FromMinutes(5), new SendWelcomeEmail { User = user });
await Bus.Chain([new A(), new B()]).Dispatch();   // fase lanjut
```

#### Event
```csharp
public record OrderShipped(Order Order) : IEvent;
public class SendShipmentNotification : Listener<OrderShipped>, IShouldQueue {
    public override Task Handle(OrderShipped e) => e.Order.Customer.Notify(new Shipped(e.Order));
}
// Event yang di-queue diserialisasi seperti job: pakai record / property publik.
await Event.Dispatch(new OrderShipped(order));
Event.Listen<OrderShipped>(e => Log.Info("Shipped {Id}", e.Order.Id));
```
Listener di-discover otomatis dari `app/Listeners`. Model events (creating, created, ...) memakai mekanisme yang sama.

#### Crypt
```csharp
var token = Crypt.Encrypt(new { userId = 1 });
var data  = Crypt.Decrypt<Payload>(token);   // lempar DecryptException jika diubah
```
Key dikelola Data Protection; di produksi disimpan ke database atau Redis agar konsisten antar server.

#### Config
```csharp
var name  = Config.Get<string>("app.name");
var limit = Config.Get("queue.retry", 3);
Config.Set("mail.driver", "log");             // runtime / test
```
`config/app.json` → key `app.*`; nilai `${ENV_NAME}` dibaca dari environment / `.env`.

#### Log
```csharp
Log.Info("User {Id} login", user.Id);
Log.Error(ex, "Gagal kirim invoice {Id}", invoice.Id);
Log.Channel("slack").Critical("Disk penuh");
```

#### Str
```csharp
Str.Slug("Halo Dunia!");            // "halo-dunia"
Str.Limit(text, 100);  Str.Random(32);  Str.Uuid();  Str.Ulid();
Str.Of(title).Trim().Lower().Replace(" ", "-").ToString();   // fluent
```

#### Arr
```csharp
var city = Arr.Get(data, "user.address.city", "-");   // dot notation
Arr.Set(data, "user.name", "Ali");
var subset = Arr.Only(input, "name", "email");
Arr.Dot(nested);  Arr.Undot(flat);  Arr.Wrap(value);
```

#### Collection
```csharp
var totals = Collect(orders)
    .Where(o => o.Paid)
    .GroupBy(o => o.CustomerId)
    .Map(g => new { Customer = g.Key, Total = g.Sum(o => o.Amount) })
    .SortByDesc(x => x.Total)
    .Take(10);
totals.Pluck(x => x.Customer);  totals.KeyBy(x => x.Customer);  totals.Chunk(100);
```
Hasil query model (`User.Get()`) mengembalikan `Collection<User>` agar terasa seperti Eloquent.

**Acceptance:** semua facade di atas bisa dipakai dari controller, job, listener, live component, dan command CLI;
setiap facade yang bertanda ✅ punya `Fake()` + assertion.

## 6. Modul

### 6.1 Routing

```csharp
Route.Get<UserController>("/users", c => c.Index);
Route.Post<UserController>("/users", c => c.Store).Middleware("auth").Name("users.store");
Route.Group(prefix: "/admin", middleware: ["auth", "admin"], () => { ... });
Route.Resource<PostController>("/posts");
```

- Controller adalah controller MVC biasa; `Route.*` mendaftarkan endpoint MVC dari lambda
  (nama method diambil dari expression, jadi salah ketik ketahuan saat compile).
- Route terpusat di `routes/web.cs` dan `routes/api.cs` (static class yang dipanggil saat bootstrap,
  bukan file yang di-load saat runtime).
- Named route + helper `Url.Route("users.store")`.
- Route model binding: parameter `User user` otomatis di-resolve dari `{user}` lewat model binder MVC
  untuk semua turunan `Model<T>`.

### 6.2 Database & Model (active record gaya Eloquent)

Keputusan: **active record penuh** di atas EF Core, semirip mungkin dengan Eloquent.

```csharp
[Table("users"), Connection("pgsql")]
public class User : Model<User> {
    public int Id { get; set; }
    [Fillable] public string FirstName { get; set; } = "";
    [Fillable] public string LastName  { get; set; } = "";
    [Hidden, Cast(typeof(Hashed))] public string Password { get; set; } = "";  // di-hash saat save, dilewati jika sudah ter-hash
    [Cast(typeof(JsonCast<Settings>))] public Settings Settings { get; set; } = new();
    [Appends]  public string FullName => $"{FirstName} {LastName}";             // accessor
    public string Nickname { get; set => field = value.Trim(); }                 // mutator sederhana (tanpa DI)

    public List<Post> Posts { get; set; } = [];                                  // relasi = navigation property EF
    public static IQuery<User> Active(IQuery<User> q) => q.Where(u => u.IsActive); // scope
}

var user = await User.Find(1);
user.FirstName = "Ali";
await user.Save();

var users = await User.Scope(User.Active).With(u => u.Posts).OrderBy(u => u.FirstName).Paginate(15);
await User.Create(new { FirstName = "Budi" });   // mass assignment, hanya [Fillable]
await user.Update(new { LastName = "Santoso" });
await user.Delete();
```

**Pemetaan Eloquent → Rakit**

| Eloquent | Rakit |
|---|---|
| `getXAttribute` / `Attribute::get` | computed property |
| `setXAttribute` / `Attribute::set` | setter property (keyword `field`, C# 14); jangan panggil facade di setter |
| cast `hashed` | `[Cast(typeof(Hashed))]` (tidak double-hash) |
| `hasMany()`, `belongsTo()` | navigation property + atribut relasi bila perlu |
| `$fillable`, `$guarded` | `[Fillable]`, `[Guarded]` |
| `$hidden`, `$visible` | `[Hidden]`, `[Visible]` (dipakai saat serialisasi JSON) |
| `$appends` | `[Appends]` |
| `$casts` | `[Cast(typeof(...))]` → `ValueConverter` EF Core |
| `$table`, `$connection` | `[Table]` (bawaan DataAnnotations), `[Connection]` |
| `isDirty()`, `getChanges()` | dari `ChangeTracker` EF |
| local scope | static method `IQuery<T> → IQuery<T>` |
| `with()` | `With()` → `Include()` |

**Implementasi**
- `Model<T>` me-resolve `DbContext` dari scope aktif (`ServiceScope`).
- `DbContext` dibangun otomatis dari semua turunan `Model<T>`; atribut diterjemahkan ke model builder EF.
- `Save()` otomatis attach ke context aktif jika model detached (misalnya model dari request yang disimpan di dalam job).
- Static query (`User.Where`, `User.Find`) mengembalikan `IQuery<T>` pembungkus `IQueryable<T>`.
- Multi-koneksi via `config/database.json`:
  ```json
  { "default": "pgsql",
    "connections": {
      "pgsql":  { "driver": "pgsql",  "host": "...", "database": "..." },
      "mysql":  { "driver": "mysql",  "host": "..." },
      "sqlite": { "driver": "sqlite", "database": "database/app.db" } } }
  ```
- Fitur bertahap: timestamps, soft delete, model events (creating/created/updating), relasi
  (HasOne, HasMany, BelongsTo, BelongsToMany), observer.
- Facade `DB` untuk query mentah dan transaksi: `await DB.Transaction(async () => { ... });`
- Satu `DbContext` per koneksi; relasi antar koneksi tidak didukung.

**Migration (gaya Laravel, ditulis manual)**

```csharp
// database/migrations/2026_01_01_000000_create_users_table.cs
public class CreateUsersTable : Migration {
    public override void Up() => Schema.Create("users", t => {
        t.Id();
        t.String("email").Unique();
        t.String("password");
        t.Timestamps();
    });
    public override void Down() => Schema.DropIfExists("users");
}
```

- `Schema` builder Rakit menerjemahkan ke `MigrationBuilder` EF, lalu SQL dihasilkan oleh
  `IMigrationsSqlGenerator` provider aktif. Satu file migration berlaku untuk semua provider.
- Tabel `migrations` (nama + batch) seperti Laravel; `rakit migrate`, `migrate:rollback`, `migrate:fresh`.
- EF hanya dipakai untuk mapping dan query, bukan untuk membuat skema (`EnsureCreated`/EF Migrations tidak dipakai).
- Karena skema dan model bisa tidak sinkron: `rakit db:check` membandingkan model EF dengan skema database.

**Risiko yang wajib diuji (fase 3):** lifetime `DbContext` lintas scope, model detached,
relasi lazy vs eager, performa change tracking pada query besar (sediakan `AsNoTracking`),
route model binding untuk turunan `Model<T>`, backing field `field` dikenali EF saat materialisasi.

### 6.3 Queue

```csharp
public class SendWelcomeEmail : Job, IShouldQueue {
    public required User User { get; init; }          // property publik agar bisa diserialisasi
    public override int Tries => 3;
    public override Task Handle() => Mail.To(User).Send(new WelcomeMail(User));
}

await new SendWelcomeEmail { User = user }.Dispatch().OnQueue("emails").Delay(TimeSpan.FromMinutes(5));
```

- Mesin queue dibangun sendiri (bukan Hangfire), identik dengan Laravel.
- Payload job diserialisasi ke JSON (tipe + property publik). Primary constructor tidak didukung
  karena parameternya menjadi field privat.
- `Handle()` tanpa parameter; service diambil lewat facade atau constructor injection
  (job di-resolve dari DI lalu property payload diisi).
- Driver: `sync`, `database` (fase awal), `redis` (fase 10).
- Tabel `jobs` dan `failed_jobs`. Pengambilan job: `SELECT ... FOR UPDATE SKIP LOCKED` di pgsql/mysql/sqlserver;
  di SQLite hanya satu worker (cukup untuk dev/test).
- Worker: `BackgroundService`, dijalankan via `rakit queue:work` atau bersama web app; graceful shutdown
  menunggu job yang sedang berjalan.
- Retry, backoff, timeout job, `rakit queue:retry`, `queue:failed`, `queue:flush`.
- Model di dalam job diserialisasi sebagai ID lalu di-fetch ulang (seperti `SerializesModels`).

### 6.4 Notification

```csharp
public class InvoicePaid(Invoice invoice) : Notification, IShouldQueue {
    public override string[] Via(object notifiable) => ["mail", "database", "broadcast"];
    public MailMessage ToMail(object n) => new MailMessage().Subject("Invoice dibayar").Line("...");
    public object ToDatabase(object n) => new { invoice.Id, invoice.Amount };
}

await user.Notify(new InvoicePaid(invoice));
await Notification.Send(users, new InvoicePaid(invoice));
```

- Channel: `mail`, `database`, `broadcast` (SignalR); channel kustom via interface `INotificationChannel`.
- Notification yang `IShouldQueue` otomatis lewat queue.

### 6.5 View

- Razor Views (`.cshtml`) lewat MVC sebagai pengganti Blade; layout, section, partial sudah tersedia.
  Controller mengembalikan `View(...)` seperti biasa.
- Komponen gaya Blade via View Components / Tag Helpers: `<x-button variant="primary">`.
- Helper: `@Route("users.index")`, `@Csrf()`, `@Old("name")`, `@Errors("name")`, `@Vite(...)` atau setara.
- Integrasi Tailwind CSS (build via Tailwind CLI) dan Alpine.js bawaan template.

### 6.6 Live Components (ala Livewire)

```csharp
public class Counter : LiveComponent {
    public int Count { get; set; }
    public void Increment() => Count++;
}
```
```html
<!-- resources/views/live/counter.cshtml -->
<div>
  <span>@Model.Count</span>
  <button live:click="Increment">+</button>
</div>
```
Pemakaian: `<live:counter />` atau `@await Live.Render<Counter>()`.

**Alur (HTTP saja, tanpa SignalR, bukan Blazor circuit):**
1. Render awal: state publik diserialisasi ke JSON, ditandatangani dengan Data Protection
   (checksum), disisipkan sebagai `live:snapshot` di elemen root.
2. Aksi klien (`live:click`, `live:model`, `live:submit`) mengirim POST ke `/_live/update`
   berisi snapshot, perubahan properti, dan method yang dipanggil.
3. Server memverifikasi checksum, rehydrate komponen, menerapkan update, memanggil method,
   merender ulang view `.cshtml` ke string lewat `IRazorViewEngine`.
4. Respons: HTML baru + snapshot baru; klien patch DOM dengan morphdom.
5. Alpine.js tetap jalan untuk interaksi lokal; jembatan `$live` di Alpine (seperti `$wire`).

**Fitur bertahap:** `live:model` (debounce/lazy), loading state, validasi, event antar komponen,
lifecycle hook (`Mount`, `Updated`), polling, upload file, lazy loading.

**Keamanan:** hanya method publik yang ditandai/diizinkan yang bisa dipanggil; snapshot
yang dimanipulasi ditolak; CSRF wajib. Key Data Protection dibagi antar server (database/Redis).

Push dari server ke komponen (realtime) tidak termasuk; SignalR hanya dipakai untuk channel
`broadcast` di Notification.

### 6.7 Validation

```csharp
public class StoreUserRequest : FormRequest {
    public override void Rules(RuleSet<StoreUserRequest> r) {
        r.Field(x => x.Email).NotEmpty().EmailAddress();
    }
}
```
Di atas FluentValidation; gagal validasi = redirect back dengan errors + old input (web)
atau 422 JSON (API).

### 6.8 Auth (gaya Laravel Breeze)

Keputusan: **tidak memakai ASP.NET Identity.** Inti auth ada di framework, sedangkan halaman
dan controller-nya di-generate ke aplikasi sehingga sepenuhnya milik developer.

**Inti (di `Rakit.Auth`)**
- Facade `Auth` di atas cookie authentication bawaan ASP.NET Core:
  `Auth.Attempt()`, `Auth.Login(user)`, `Auth.User()`, `Auth.Id()`, `Auth.Check()`, `Auth.Logout()`.
- Facade `Hash`: `Hash.Make()`, `Hash.Check()`, `Hash.NeedsRehash()` (bcrypt atau PBKDF2).
- User adalah `Model<User>` biasa yang mengimplementasikan `IAuthenticatable`.
- Middleware `auth` dan `guest`; `Redirect.Intended()` setelah login.
- Remember me (token di tabel users), rate limiting login (ASP.NET Core rate limiter).
- Token reset password (tabel `password_reset_tokens`) dan verifikasi email (signed URL).
- Guard bisa diperluas: `web` (cookie) sekarang, `api` (token) belakangan.

```csharp
if (await Auth.Attempt(new { request.Email, request.Password }, remember: true))
    return Redirect.Intended("/dashboard");
return Back().WithErrors(new { Email = "Email atau password salah" });
```

**Scaffolding: `rakit make:auth`** menghasilkan ke aplikasi:
- Controller: login, register, logout, lupa password, reset password, verifikasi email.
- View Razor + Tailwind + Alpine untuk semua halaman di atas, plus layout guest dan app.
- Migration: users, password_reset_tokens.
- Route di `routes/auth.cs`.
- Test dasar untuk alur login dan register.

**Belakangan (paket terpisah, seperti Fortify dan Socialite):** 2FA, OAuth/login sosial, API token.

### 6.9 CLI (`rakit`)

```
rakit new MyApp
rakit serve
rakit make:controller UserController
rakit make:model Post --migration
rakit make:migration create_posts_table
rakit make:job SendWelcomeEmail
rakit make:notification InvoicePaid
rakit make:live Counter
rakit make:auth
rakit migrate | migrate:rollback | migrate:fresh --seed
rakit db:check
rakit queue:work --queue=emails | queue:retry | queue:failed
rakit route:list
```
Command kustom aplikasi di-discover otomatis dari `app/Console/Commands`.

### 6.10 Testing

```csharp
Queue.Fake();
await Post("/users", new { Name = "Ali" }).AssertRedirect("/users");
Queue.AssertPushed<SendWelcomeEmail>();
```
Fake untuk Queue, Mail, Notification, Event, Cache, Storage. Helper `ActingAs(user)` untuk test dengan user login.

## 7. Roadmap

Strategi: **vertical slice dulu.** Fase 2 membangun sample blog end-to-end dengan versi minimal tiap modul
agar desain API teruji oleh aplikasi nyata, baru setelah itu tiap modul dilengkapi.

| Fase | Isi | Selesai jika |
|---|---|---|
| 0 | Solution, CI, template `rakit-app`, `samples/SampleApp` (blog) | `dotnet new rakit-app` jalan dan render halaman |
| 1 | Core: bootstrap, ServiceScope, Facade + Fake (`AsyncLocal`), ServiceProvider, `Config`, `Log`, `Crypt`, `Hash`; Support: `Str`, `Arr`, `Collection` | Facade jalan di request, background service, CLI; test paralel dengan Fake hijau |
| 2 | **Vertical slice:** `Route` + controller MVC + view helper + Tailwind/Alpine; `Model<T>` minimal (Find, Where, Create, Update, Delete, Fillable, Hidden, `Hashed`); `Schema` builder + `rakit migrate` (sqlite, pgsql); FormRequest; Auth dasar (`Auth`, middleware auth/guest, login/register/logout ditulis di sample app) | Di sample blog: register, login, CRUD post dengan error validasi + old input, kode sama di sqlite dan pgsql |
| 3 | Database lengkap: relasi (HasOne, HasMany, BelongsTo, BelongsToMany), Cast, Appends, timestamps, soft delete, model events, multi-koneksi, mysql + sqlserver, `migrate:rollback/fresh`, `db:check` | Semua risiko di 6.2 punya test; migration sama jalan di 4 provider |
| 4 | Queue (dibangun sendiri): sync + database driver, worker, retry/backoff, `failed_jobs`; `Event` + listener (termasuk queued) | Job dan queued listener dieksekusi 2 worker paralel tanpa dobel; retry dan failed teruji |
| 5 | `Http` client dan `Storage` (local, public, S3) | Upload file ke S3/MinIO dan panggil API eksternal dengan Fake di test |
| 6 | CLI `rakit`: make:*, migrate, queue:*, route:list, command kustom; `make:auth` diekstrak dari kode auth sample app | Semua generator menghasilkan kode yang compile |
| 7 | Mail + Notification (mail, database, broadcast via SignalR); Auth lanjutan: `Gate` + policy, remember me, rate limit login, reset password, verifikasi email | `user.Notify()` lewat queue terkirim ke 3 channel; reset password via email jalan end-to-end |
| 8 | Live Components MVP: click, model, render, snapshot ber-checksum | Counter + form live dengan validasi jalan |
| 9 | Live lanjutan: event, lifecycle, loading, polling, upload | Sample app interaktif penuh |
| 10 | Redis driver (queue, cache), dokumentasi | Siap dipakai proyek internal |

## 8. Keputusan

- Nama: **Rakit**, namespace `Rakit.*`, CLI `rakit`.
- View & HTTP: **MVC controller + Razor `.cshtml`** (bukan Minimal API / `.razor`).
- Route: lambda generik `Route.Get<PostController>("/posts/{post}", c => c.Show)`, terpusat di `routes/*.cs`.
- Model: active record penuh gaya Eloquent di atas EF Core, dengan custom attribute (accessor, mutator, cast).
  Relasi memakai navigation property.
- Migration: **gaya Laravel, ditulis manual** dengan `Schema` builder Rakit; DDL via `MigrationBuilder` EF.
  EF Migrations tidak dipakai.
- Queue: **dibangun sendiri** (tidak membungkus Hangfire). Job memakai property publik, `Handle()` tanpa parameter.
- Live Components: **HTTP saja**. SignalR hanya untuk channel `broadcast`.
- Auth: gaya Laravel Breeze di atas cookie auth ASP.NET Core, tanpa ASP.NET Identity.
- Facade: Route, Http, DB, Schema, Storage, Auth, Hash, Gate, Queue, Event, Mail, Notification, Cache, Crypt, Config, Log.
  Helper statis: Str, Arr, Collection.
- Fake facade disimpan di `AsyncLocal` agar aman untuk test paralel.
- Distribusi NuGet: satu paket inti `Rakit` + paket terpisah hanya untuk dependensi berat
  (`Rakit.Database.Postgres`, `Rakit.Database.MySql`, `Rakit.Database.SqlServer`, `Rakit.Storage.S3`, `Rakit.Redis`),
  plus `Rakit.Cli` (dotnet tool) dan template `rakit-app`. Project di `src/` tetap dipisah per modul untuk kerapian kode.
- Target: **internal dulu**; dibuka ke publik setelah API stabil (setelah Fase 10). Breaking change bebas sebelum itu.
- Roadmap: vertical slice dulu (Fase 2), lalu modul dilengkapi.

## 9. Pertanyaan Terbuka

- (belum ada)
