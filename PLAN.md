# PLAN.md — Framework Web .NET Gaya Laravel

> Nama: **DotBlaze** (kobaran api: nyala yang cepat dan bertenaga — performa tinggi, cepat, bersemangat). Namespace: `DotBlaze.*`, CLI: `dotblaze`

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
| ORM | EF Core 10 (Sqlite di paket inti; Npgsql, MySql.EntityFrameworkCore resmi Oracle, SqlServer di paket driver). Pomelo belum mendukung EF Core 10 |
| Migration | Gaya Laravel: file ditulis manual dengan `Schema` builder DotBlaze; DDL dihasilkan lewat `MigrationBuilder` EF per provider |
| View | Razor Views (`.cshtml`), View Components, Tag Helpers |
| Validasi | FluentValidation |
| Mail | MailKit |
| Realtime/broadcast | SignalR |
| Cache | `IDistributedCache` (memory, Redis) |
| CLI | `dotnet tool` `dotblaze` tanpa System.CommandLine: parser signature gaya Laravel sendiri (`Command.Signature`) |
| Frontend | Tailwind CSS, Alpine.js, morphdom |
| Test | xUnit |

## 4. Struktur Solution

```
src/
  DotBlaze/                 # paket inti "DotBlaze": satu project, modul dipisah per folder
    Support/             # Str, Arr, Collection<T> (helper murni, tanpa DI)
    Core/                # Application, ServiceScope, Facade, Provider, config loader
    Facades/             # Config, Log, Crypt, Hash, ... (modul berikutnya menambah folder sendiri:
                         #   Routing, Database, Queue, Notifications, Mail, Validation, Auth, Http,
                         #   Storage, View, Live, Testing)
  DotBlaze.Database.Postgres/ DotBlaze.Database.MySql/ DotBlaze.Database.SqlServer/   # paket dependensi berat
  DotBlaze.Storage.S3/  DotBlaze.Redis/
  DotBlaze.Cli/             # dotnet tool "dotblaze" (make:*, migrate, queue:work, serve)
templates/
  dotblaze-app/             # dotnet new template (starter kit)
tests/
  DotBlaze.Tests/  SampleApp.Tests/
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
var app = DotBlaze.Application.Create(args);
app.Run();
```

`Application.Create` membangun `WebApplication`, memuat `.env` dan `config/*.json`, mendaftarkan semua modul,
menjalankan provider aplikasi (`Register` lalu `Boot`). Route dipasang oleh `app/Providers/RouteServiceProvider`
(seperti Laravel). Provider ditemukan otomatis dari assembly aplikasi.

### 5.2 Facade

- `ServiceScope` menyimpan `IServiceProvider` aktif di `AsyncLocal<IServiceProvider>`.
- Middleware mengisi scope per request dari `HttpContext.RequestServices`.
- Di luar request (worker queue, CLI, scheduler) framework membuat scope sendiri.
- `Facade.Resolve<T>()` me-resolve service dari scope aktif; facade (`Config`, `Log`, ...) adalah static class di atasnya.
- `Facade.Swap<T>(instance)` menukar implementasi untuk test (dipakai oleh `Log.Fake()` dll.). Fake disimpan di
  `AsyncLocal`, bukan static global, agar test xUnit yang berjalan paralel tidak saling menimpa.
  Panggil `Fake()` langsung di method test, bukan di helper async (nilai `AsyncLocal` tidak mengalir balik ke pemanggil).

**Acceptance:** facade bekerja di controller, job, dan CLI; error jelas jika tidak ada scope aktif;
dua test paralel dengan `Log.Fake()` tidak saling melihat log (✅ Fase 1).

### 5.3 Service Provider

```csharp
public class AppServiceProvider : Provider {
    public override void Register(IServiceCollection services, IConfiguration config) { }
    public override void Boot(WebApplication app) { }
}
```
Base class bernama `Provider`, bukan `ServiceProvider`, karena `ServiceProvider` bentrok dengan
`Microsoft.Extensions.DependencyInjection.ServiceProvider` yang otomatis di-import di aplikasi web.

### 5.4 Daftar Facade & Helper

Ada dua jenis:
- **Facade**: meneruskan ke service di DI, punya `Fake()` untuk test, bisa diganti implementasinya.
- **Helper statis**: utilitas murni tanpa state dan tanpa DI (`Str`, `Arr`, `Collection`).
  Di Laravel juga begitu: `Str` dan `Arr` bukan facade.

| Facade / Helper | Di atas (.NET) | Fake |
|---|---|---|
| `Route` | endpoint routing MVC (`MapControllerRoute`) | – |
| `Http` | `IHttpClientFactory` + retry bawaan DotBlaze (tanpa Polly) | ✅ |
| `DB` | EF Core `DbContext`, `Database.SqlQuery` | – (pakai SQLite in-memory) |
| `Storage` | abstraksi `IFilesystem`; driver local, S3 (AWSSDK, kompatibel MinIO) | ✅ |
| `Auth` | cookie authentication ASP.NET Core | `ActingAs()` (belum ada; bersama DotBlaze.Testing) |
| `Hash` | PBKDF2-SHA256 (`Rfc2898DeriveBytes`, 600k iterasi default) | – |
| `Gate` | registry DotBlaze sendiri (closure + `Policy<T>`), async | – (uji dengan `Gate.ForUser(user)`) |
| `Queue` | `DotBlaze.Queue` (driver sync, database, redis) | ✅ |
| `Event` | dispatcher in-process DotBlaze; listener bisa `IShouldQueue` | ✅ |
| `Mail` | MailKit (transport smtp, log, array) | ✅ |
| `Notification` | `DotBlaze.Notifications` | ✅ |
| `Cache` | `ICacheStore` DotBlaze (memory, redis): JSON, counter atomik, lock | ✅ |
| `Schema` | `MigrationBuilder` EF (untuk file migration) | – |
| `Crypt` | ASP.NET Core Data Protection | – |
| `URL` | route registry DotBlaze + Data Protection (signed URL) | – |
| `RateLimiter` | store `Cache` (`cache.limiter`); middleware `throttle` + named limiter `RateLimiter.For` | – (pakai `Cache.Fake()`) |
| `Password` | tabel `password_reset_tokens` + notification `ResetPassword` | – |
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
Key dikelola Data Protection dan secara default disimpan di `storage/framework/keys` (override: `app.keys_path`),
dengan application name tetap (`app.name`). Banyak server harus berbagi folder itu atau memakai key store lain (database/Redis).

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
  untuk semua turunan `Model<T>`; tidak ditemukan → 404.
- `Route.Resource<PostController>("/posts")` → nama `posts.index` ... `posts.destroy`, parameter `{post}`.
- Middleware route lewat alias: `auth`, `guest`, `verified`, `signed`, `csrf`, `trim-strings`, `throttle` bawaan; alias aplikasi
  `Route.AliasMiddleware<T>("admin")`; parameter `role:admin,editor` (`IParameterizedRouteMiddleware`).
- Group middleware seperti Laravel: `web` (trim-strings, csrf) = default semua route, `api` (trim-strings, throttle:api) untuk
  `routes/api.cs`; `Route.MiddlewareGroup/PushMiddlewareToGroup/PrependMiddlewareToGroup`, `.WithoutMiddleware(...)`.
- Form HTML memakai `_method` (PUT/PATCH/DELETE) lewat `UseHttpMethodOverride`.
- Template menambahkan `<Using Include="DotBlaze.Route" Alias="Route" />` karena `Microsoft.AspNetCore.Routing.Route`
  juga ada di implicit usings.
- Namespace controller di template `DotBlazeApp.Controllers` (bukan `DotBlazeApp.Http.Controllers`): namespace `Http`
  akan menutupi facade `Http` di dalam controller.

### 6.2 Database & Model (active record gaya Eloquent)

Keputusan: **active record penuh** di atas EF Core, semirip mungkin dengan Eloquent.

```csharp
[Table("users"), Connection("pgsql")]
public class User : Model<User> {
    public long Id { get; set; }                                                  // t.Id() = bigint
    [Fillable] public string FirstName { get; set; } = "";
    [Fillable] public string LastName  { get; set; } = "";
    [Hidden, Cast(typeof(Hashed))] public string Password { get; set; } = "";  // di-hash saat save, dilewati jika sudah ter-hash
    [Cast(typeof(JsonCast<Settings>))] public Settings Settings { get; set; } = new();
    [Appends]  public string FullName => $"{FirstName} {LastName}";             // accessor
    public string Nickname { get; set => field = value.Trim(); }                 // mutator sederhana (tanpa DI)

    public List<Post> Posts { get; set; } = [];                                  // relasi = navigation property EF
    public static Query<User> Active(Query<User> q) => q.Where(u => u.IsActive);   // scope
}

var user = await User.Find(1);
user.FirstName = "Ali";
await user.Save();

var users = await User.Scope(User.Active).With(u => u.Posts).OrderBy(u => u.FirstName).Paginate(15);
await User.Create(new { FirstName = "Budi" });   // mass assignment, hanya [Fillable]
await user.Update(new { LastName = "Santoso" });
await user.Delete();
```

**Pemetaan Eloquent → DotBlaze**

| Eloquent | DotBlaze |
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
| local scope | static method `Query<T> → Query<T>` |
| `with()` | `With()` → `Include()` |

**Implementasi**
- `Model<T>` me-resolve `DbContext` dari scope aktif (`ServiceScope`).
- `DbContext` dibangun otomatis dari semua turunan `Model<T>`; atribut diterjemahkan ke model builder EF.
- `Save()` otomatis attach ke context aktif jika model detached (misalnya model dari request yang disimpan di dalam job).
- Static query (`User.Where`, `User.Find`) mengembalikan `Query<T>` pembungkus `IQueryable<T>`.
- Tidak ada lazy loading: relasi dimuat dengan `With()` (eager) atau `await model.Load(m => m.Posts)`.
- Konvensi nama: tabel jamak snake_case (`[Table]` untuk pengecualian), kolom snake_case,
  tabel pivot many-to-many `post_tag` dengan kolom `post_id`/`tag_id`.
- Model events dikirim lewat facade `Event` (`Created<User>`, `Updating<User>`, ...), jadi `Event.Fake()` ikut menangkapnya.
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
[Migration("2026_01_01_000000_create_users_table")]   // nama = urutan, seperti nama file Laravel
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

- `Schema` builder DotBlaze menerjemahkan ke `MigrationBuilder` EF, lalu SQL dihasilkan oleh
  `IMigrationsSqlGenerator` provider aktif. Satu file migration berlaku untuk semua provider.
- Tabel `migrations` (nama + batch) seperti Laravel; `dotblaze migrate`, `migrate:rollback`, `migrate:fresh`.
- EF hanya dipakai untuk mapping dan query, bukan untuk membuat skema (`EnsureCreated`/EF Migrations tidak dipakai).
- Karena skema dan model bisa tidak sinkron: `dotblaze db:check` membandingkan model EF dengan skema database.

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
- `Handle()` tanpa parameter; service diambil lewat facade atau `Service<T>()` (constructor injection
  tidak didukung karena job dibuat ulang dari JSON).
- Driver: `sync`, `database` (fase awal), `redis` (Fase 10 ✅, paket `DotBlaze.Redis`: list `queues:{q}` + sorted set
  `:delayed`/`:reserved`, pop lewat Lua seperti Laravel). Driver dari paket mendaftar `IQueueConnector` (keyed service);
  worker bekerja lewat `IWorkableQueue`. `failed_jobs` selalu di database default.
- Tabel `jobs` dan `failed_jobs` (migration ada di template). Job diklaim dengan `UPDATE` bersyarat
  (bukan `SELECT ... FOR UPDATE SKIP LOCKED`), jadi aman untuk banyak worker di semua provider termasuk SQLite.
- Worker: `BackgroundService`, dijalankan via `dotblaze queue:work` atau bersama web app; graceful shutdown
  menunggu job yang sedang berjalan.
- Retry, backoff, `queue:retry`, `queue:failed`, `queue:flush`.
- Timeout (`public override TimeSpan? Timeout`), gabungan cara .NET dan Laravel, karena .NET tidak bisa menghentikan paksa kode:
  1. Saat batas waktu habis, `Cancellation` milik job dibatalkan (facade `Http` memakainya otomatis; EF/file/delay
     harus diberi token). Percobaan dihitung gagal dengan `JobTimeoutException`, lalu retry atau `failed_jobs`.
  2. Job yang mengabaikan token dan masih jalan setelah masa tenggang 10 detik: `queue:work` mencatat kegagalan lalu
     keluar dengan exit code 1, dan process supervisor (systemd/Docker/Kubernetes) menyalakan worker baru, seperti Laravel.
     Worker di dalam web app tidak bisa keluar: job langsung masuk `failed_jobs` (tidak di-retry agar tidak jalan dobel)
     dan tetap berjalan di latar belakang.
  3. Worker menolak start bila `Timeout` + masa tenggang ≥ `retry_after` koneksi queue (job yang masih jalan akan diambil lagi).
- Ctrl+C pada `queue:work` menunggu job yang sedang jalan selesai.
- Model di dalam job diserialisasi sebagai ID lalu di-fetch ulang (seperti `SerializesModels`).

### 6.4 Notification

```csharp
public class InvoicePaid : Notification, IShouldQueue {
    public required Invoice Invoice { get; init; }      // property publik (bukan primary constructor) agar bisa di-queue
    public override string[] Via(object notifiable) => ["mail", "database", "broadcast"];
    public override MailMessage ToMail(object n) => new MailMessage().Subject("Invoice dibayar").Line("...");
    public override object ToArray(object n) => new { Invoice.Id, Invoice.Amount };
}

await user.Notify(new InvoicePaid { Invoice = invoice });
await Notification.Send(users, new InvoicePaid { Invoice = invoice });
```

- Channel: `mail`, `database`, `broadcast` (SignalR); channel kustom via `INotificationChannel` + `services.AddNotificationChannel<T>("sms")` (keyed service).
- Notification yang `IShouldQueue` otomatis lewat queue: satu job per notifiable per channel (seperti Laravel), id notification sama.
- `Notification` adalah base class sekaligus facade (static `Send`, `SendNow`, `Route`, `Fake`), karena C# tidak bisa punya dua tipe bernama sama.
- Penerima: model yang `INotifiable` (`RouteNotificationFor(channel)` default: property `Email`, model itu sendiri, grup SignalR `"{Type}.{id}"`).
- Database: tabel `notifications` (id uuid string, type, notifiable_type, notifiable_id string, data JSON, read_at); `user.Notifications()`,
  `UnreadNotifications()`, `MarkNotificationsAsRead()`, model `DatabaseNotification` (didaftarkan framework di setiap DbContext).
- Broadcast: hub `BroadcastHub` di `/broadcasting`; user login otomatis masuk grupnya. Batasan: dikirim dari proses `queue:work` terpisah
  tidak sampai ke browser (koneksi ada di proses web); perlu backplane Redis (Fase 10). Sampai itu: worker di dalam web app atau `SendNow`.

Mail (Fase 7 ✅): `Mailable` dengan `Build()` → `MailMessage` (baris + tombol dengan template HTML bawaan, view Razor tanpa layout, atau HTML/teks),
`Mail.To(user).Send(...)`, `Queue`, `Later`; mailable `IShouldQueue` selalu di-queue (job `SendQueuedMailable`). Transport `smtp` (MailKit),
`log`, `array`, atau kustom via `AddMailTransport<T>(name)`. Subject default dari nama kelas.

### 6.5 View

- Razor Views (`.cshtml`) lewat MVC sebagai pengganti Blade; layout, section, partial sudah tersedia.
  Controller mengembalikan `View(...)` seperti biasa.
- Komponen gaya Blade via View Components / Tag Helpers: `<x-button variant="primary">`.
- Base view `DotBlazePage<TModel>` (`@inherits` di `_ViewImports`) dengan helper `@Route("users.index")`, `@Csrf()`,
  `@Method("PUT")`, `@Old("name")`, `@Errors("name")`, `@Error("name")`. `@Csrf()` wajib di setiap form POST
  yang punya atribut `action` (seperti `@csrf` di Blade).
- Aset: `npm run build` (Tailwind CLI + salin Alpine) ke `wwwroot/build`; layout memakai `asp-append-version`.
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
Pemakaian: `@(await Live.Render<Counter>())` (tanda kurung wajib untuk generic di markup Razor). Sintaks tag `<live:counter />`
tidak dibuat: tag helper tidak bisa mencocokkan nama tag dengan wildcard tanpa memeriksa setiap elemen.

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

Fase 8–9 ✅ (`src/DotBlaze/Live`, docs/live.md):
- Snapshot = JSON `{data, memo}` terbaca oleh klien (untuk `$live`), ditandatangani terpisah (`live:checksum`, Data Protection atas SHA-256).
  Model di state disimpan sebagai id dan di-fetch ulang; properti model otomatis `[Locked]`.
- Endpoint minimal API: `POST /_live/update` (CSRF lewat header `RequestVerificationToken`, 419 bila salah), `POST /_live/upload`,
  `GET /_live/live.js` (morphdom 2.7.8 + live.js, embedded resource, tanpa npm).
- Nama komponen = kebab-case nama kelas, view `resources/views/live/{name}.cshtml`, namespace aplikasi `X.LiveComponents`
  (bukan `X.Live`, yang akan menutupi facade `Live`). Hanya tipe di assembly aplikasi yang bisa di-instansiasi.
- Aksi = method publik yang dideklarasikan di komponen (bukan hook, bukan member base class). `live:model` default deferred (Livewire 3),
  `.live`/`.debounce.Xms`/`.blur`/`.change`. Validasi: `LiveComponent<TSelf>.Rules` + `Validate()`/`ValidateOnly()`.
- Anak komponen: dicocokkan per `key` (default posisi); saat parent re-render, server mengirim placeholder dan morphdom melewati anak.
- Upload: file sementara di `storage/app/live-tmp`, referensi token bertanda tangan 24 jam; `LiveFile.Store()` ke disk.
- Diuji: `SampleApp.Tests/LiveTest.cs` (HTTP) dan `tests/Browser/live.e2e.js` (Playwright/Chromium, job CI `browser`).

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
atau 422 JSON (API). Kelas ditulis `StoreUserRequest : FormRequest<StoreUserRequest>` (C# butuh tipe diri sendiri
sebagai parameter generik). Flash data (errors, old input, `With()`) hidup tepat satu request, seperti Laravel.

### 6.8 Auth (gaya Laravel Breeze)

Keputusan: **tidak memakai ASP.NET Identity.** Inti auth ada di framework, sedangkan halaman
dan controller-nya di-generate ke aplikasi sehingga sepenuhnya milik developer.

**Inti (di `DotBlaze.Auth`)**
- Facade `Auth` di atas cookie authentication bawaan ASP.NET Core:
  `Auth.Attempt()`, `Auth.Login(user)`, `Auth.User()`, `Auth.Id()`, `Auth.Check()`, `Auth.Logout()`.
- Facade `Hash`: `Hash.Make()`, `Hash.Check()`, `Hash.NeedsRehash()` (PBKDF2-SHA256; `Hash.IsHashed()` dipakai cast `Hashed`).
- User adalah `Model<User>` biasa yang mengimplementasikan `IAuthenticatable`.
- Middleware `auth` dan `guest`; `Redirect.Intended()` setelah login.
- Remember me (token di tabel users), rate limiting login (facade `RateLimiter` di atas `IDistributedCache`, bukan middleware
  ASP.NET Core: hanya kegagalan yang dihitung dan dihapus saat login berhasil, seperti Breeze).
- Token reset password (tabel `password_reset_tokens`) dan verifikasi email (signed URL).
- Fase 7 ✅: cookie login selalu session; "remember me" = cookie `.dotblaze.remember` terenkripsi (id | remember_token | sidik jari hash password),
  400 hari; token diganti saat logout dan saat reset password. Default interface method (`HasVerifiedEmail`, `SendEmailVerificationNotification`,
  `SetRememberToken`, ...) juga tersedia sebagai extension method karena C# tidak mengekspos DIM pada tipe kelas.
  Middleware baru: `verified`, `signed`. `Gate` + `Policy<TModel>` (auto-discover), `Authorize()` di controller, `.Can()` di route
  (setelah model binding, lewat MVC filter), `await Can()` di view; `AuthorizationException` → 403.
- Guard bisa diperluas: `web` (cookie) sekarang, `api` (token) belakangan.

```csharp
if (await Auth.Attempt(new { request.Email, request.Password }, remember: true))
    return Redirect.Intended("/dashboard");
return Back().WithErrors(new { Email = "Email atau password salah" });
```

**Scaffolding: `dotblaze make:auth`** menghasilkan ke aplikasi:
- Controller: login, register, logout, lupa password, reset password, verifikasi email.
- View Razor + Tailwind + Alpine untuk semua halaman di atas, plus layout guest dan app.
- Migration: users, password_reset_tokens.
- Route di `routes/auth.cs`.
- Test dasar untuk alur login dan register.

**Belakangan (paket terpisah, seperti Fortify dan Socialite):** 2FA, OAuth/login sosial, API token.

### 6.9 CLI (`dotblaze`)

```
dotblaze new MyApp
dotblaze serve
dotblaze make:controller UserController
dotblaze make:model Post --migration
dotblaze make:migration create_posts_table
dotblaze make:job SendWelcomeEmail
dotblaze make:notification InvoicePaid
dotblaze make:live Counter
dotblaze make:auth
dotblaze migrate | migrate:rollback | migrate:fresh --seed
dotblaze db:check
dotblaze queue:work --queue=emails | queue:retry | queue:failed
dotblaze route:list
```
Command kustom aplikasi (`: Command`, namespace `X.Commands`, folder `app/Commands`) di-discover otomatis dari assembly aplikasi.

Sudah ada (Fase 2–5): command bawaan dijalankan lewat aplikasi itu sendiri, seperti artisan:
`dotnet run -- migrate | migrate:rollback | migrate:reset | migrate:fresh | migrate:status | db:check |
db:seed | queue:work | queue:failed | queue:retry | queue:flush | route:list | list`.
Seeder sudah ada: `Seeder` dengan `Run()` dan `Call<T>()`, `DatabaseSeeder` sebagai titik masuk,
`db:seed [--class=Nama]`, dan `migrate`/`migrate:fresh --seed`. Model factory belum ada.
Fase 6 ✅: tool `dotblaze` (`src/DotBlaze.Cli`, tanpa referensi ke framework) menjalankan `new`, `serve`, dan `make:*` sendiri;
command lain diteruskan ke `dotnet run --project <app> -- <args>`. Generator: controller (`--resource`, `--model`), model (`-m`),
migration (create/table dari nama), seeder, request, middleware, provider, job (`--sync`), event, listener (`--event`, `--queued`),
command, auth. `make:auth` menyalin file auth SampleApp (embedded resource) sehingga stub-nya ikut teruji oleh SampleApp.Tests;
Fase 7 ✅: `make:auth` juga menyalin lupa/reset password dan verifikasi email (controller, request, view); generator baru `make:mail`
(`--queued`), `make:notification` (`--sync`), `make:policy` (`--model`). `make:live` menyusul bersama fiturnya (Fase 8).

### 6.10 Testing

```csharp
Queue.Fake();
await Post("/users", new { Name = "Ali" }).AssertRedirect("/users");
Queue.AssertPushed<SendWelcomeEmail>();
```
Fake untuk Queue, Mail, Notification, Event, Cache, Storage. Helper `ActingAs(user)` untuk test dengan user login.
Sudah ada: fake Queue, Event, Log, Http, Storage, Mail, Notification; transport mail `array` untuk test end-to-end (mengikuti link di email).
Belum ada: `ActingAs`, helper `Post(...).AssertRedirect`, dan fake yang mengalir ke request di WebApplicationFactory (paket DotBlaze.Testing).

## 7. Roadmap

Strategi: **vertical slice dulu.** Fase 2 membangun sample blog end-to-end dengan versi minimal tiap modul
agar desain API teruji oleh aplikasi nyata, baru setelah itu tiap modul dilengkapi.

| Fase | Isi | Selesai jika |
|---|---|---|
| 0 ✅ | Solution, CI, template `dotblaze-app`, `samples/SampleApp` (blog) | `dotnet new dotblaze-app` jalan dan render halaman |
| 1 ✅ | Core: bootstrap, ServiceScope, Facade + Fake (`AsyncLocal`), ServiceProvider, `Config`, `Log`, `Crypt`, `Hash`; Support: `Str`, `Arr`, `Collection` | Facade jalan di request, background service, CLI; test paralel dengan Fake hijau |
| 2 ✅ | **Vertical slice:** `Route` + controller MVC + view helper + Tailwind/Alpine; `Model<T>` minimal (Find, Where, Create, Update, Delete, Fillable, Hidden, `Hashed`); `Schema` builder + `dotblaze migrate` (sqlite, pgsql); FormRequest; Auth dasar (`Auth`, middleware auth/guest, login/register/logout ditulis di sample app) | Di sample blog: register, login, CRUD post dengan error validasi + old input, kode sama di sqlite dan pgsql |
| 3 ✅ | Database lengkap: relasi (HasOne, HasMany, BelongsTo, BelongsToMany), Cast, Appends, timestamps, soft delete, model events, multi-koneksi, mysql + sqlserver, `migrate:rollback/fresh`, `db:check` | Semua risiko di 6.2 punya test; migration sama jalan di 4 provider |
| 4 ✅ | Queue (dibangun sendiri): sync + database driver, worker, retry/backoff, `failed_jobs`; `Event` + listener (termasuk queued) | Job dan queued listener dieksekusi 2 worker paralel tanpa dobel; retry dan failed teruji |
| 5 ✅ | `Http` client dan `Storage` (local, public, S3) | Upload file ke S3/MinIO dan panggil API eksternal dengan Fake di test |
| 6 ✅ | CLI `dotblaze`: make:*, migrate, queue:*, route:list, command kustom; `make:auth` diekstrak dari kode auth sample app | Semua generator menghasilkan kode yang compile |
| 7 ✅ | Mail + Notification (mail, database, broadcast via SignalR); Auth lanjutan: `Gate` + policy, remember me, rate limit login, reset password, verifikasi email | `user.Notify()` lewat queue terkirim ke 3 channel; reset password via email jalan end-to-end |
| 8 ✅ | Live Components MVP: click, model, render, snapshot ber-checksum | Counter + form live dengan validasi jalan |
| 9 ✅ | Live lanjutan: event, lifecycle, loading, polling, upload | Sample app interaktif penuh |
| 10 ✅ | Redis driver (queue, cache), dokumentasi | Siap dipakai proyek internal |

Verifikasi: lokal di SQLite dan disk lokal; pgsql, mysql, sqlsrv (job `databases`), S3 (server moto, karena image `minio/minio`
sudah tidak ada di Docker Hub), SMTP (Mailpit), Redis, dan browser (Playwright) diuji di CI, dan semua job sudah hijau
(November 2026). Acceptance notification (queue database → worker → mail array + tabel notifications + klien SignalR)
diuji di `SampleApp.Tests` (`QueuedNotificationTest`).

## 7b. Dokumentasi

Folder `docs/` berisi dokumentasi penggunaan dalam bahasa Inggris, satu file per topik seperti laravel/docs
(`docs/documentation.md` = daftar isi, `docs/readme.md` = aturan penulisan). Setiap perubahan API wajib memperbarui
halaman terkait; fitur yang belum ada ditulis sebagai catatan "Not Yet Available" dengan nomor fase.

## 8. Keputusan

- Nama: **DotBlaze**, namespace `DotBlaze.*`, CLI `dotblaze`.
- View & HTTP: **MVC controller + Razor `.cshtml`** (bukan Minimal API / `.razor`).
- Route: lambda generik `Route.Get<PostController>("/posts/{post}", c => c.Show)`, terpusat di `routes/*.cs`.
- Model: active record penuh gaya Eloquent di atas EF Core, dengan custom attribute (accessor, mutator, cast).
  Relasi memakai navigation property.
- Migration: **gaya Laravel, ditulis manual** dengan `Schema` builder DotBlaze; DDL via `MigrationBuilder` EF.
  EF Migrations tidak dipakai.
- Queue: **dibangun sendiri** (tidak membungkus Hangfire). Job memakai property publik, `Handle()` tanpa parameter.
- Live Components: **HTTP saja**. SignalR hanya untuk channel `broadcast`.
- Gate: registry sendiri (async, closure + policy), bukan `IAuthorizationService`; tidak ada `Gate.Fake()` (Laravel juga tidak), uji dengan `Gate.ForUser`.
- URL absolut di luar request (mail/notification di queue) memakai config `app.url`; facade bernama `URL` agar tidak bentrok dengan `Controller.Url`.
  Signed URL ditandatangani dengan Data Protection atas path + query (bukan host).
- Auth: gaya Laravel Breeze di atas cookie auth ASP.NET Core, tanpa ASP.NET Identity.
- Facade: Route, Http, DB, Schema, Storage, Auth, Hash, Gate, Queue, Event, Mail, Notification, Cache, Crypt, Config, Log.
  Helper statis: Str, Arr, Collection.
- Fake facade disimpan di `AsyncLocal` agar aman untuk test paralel.
- Distribusi NuGet: satu paket inti `DotBlaze` + paket terpisah hanya untuk dependensi berat
  (`DotBlaze.Database.Postgres`, `DotBlaze.Database.MySql`, `DotBlaze.Database.SqlServer`, `DotBlaze.Storage.S3`, `DotBlaze.Redis`),
  dimuat otomatis berdasarkan nama driver di config; namespace-nya `DotBlaze.Drivers` (bukan `DotBlaze.Storage.*`, yang akan menutupi facade `Storage`),
  plus `DotBlaze.Cli` (dotnet tool) dan template `dotblaze-app`. Paket inti = satu project `src/DotBlaze`, modul dipisah per folder.
- Target: **internal dulu**; dibuka ke publik setelah API stabil (setelah Fase 10). Breaking change bebas sebelum itu.
- Roadmap: vertical slice dulu (Fase 2), lalu modul dilengkapi.

## 9. Pertanyaan Terbuka

- (belum ada)

## 10. Fase 10 ✅ — Redis, Cache, dokumentasi

- Paket `DotBlaze.Redis` (StackExchange.Redis 2.x): koneksi di `config/database.json` → `"redis": { "default": {...} }` (host/port/password/
  database/tls/url/prefix). Dimuat lewat `IDotBlazePackage` bila ada setting dengan driver `redis`; koneksi queue/cache yang hanya terdaftar
  gagal saat dipakai bila paket tidak ada, sedangkan `app.keys_driver`/`broadcasting.driver` = redis gagal saat startup.
- Isinya: driver queue `redis`, store cache `redis` (INCRBY, SET NX untuk lock), key Data Protection di Redis (`app.keys_driver`),
  backplane SignalR (`broadcasting.driver`; prefix koneksi juga mem-prefix channel pub/sub, terbukti terisolasi di test), facade `Redis`.
- Facade `Cache` di inti (bukan `IDistributedCache`, yang tidak punya increment atomik dan lock): `Get/Put/Add/Remember/Pull/Increment/
  Forget/Flush/Lock`, `Cache.Fake()`, perintah `cache:clear`. `RateLimiter` pindah ke store cache (`cache.limiter`), pola Laravel
  (timer + counter dengan `Add` lalu increment atomik).
- Diuji dengan Redis sungguhan (env `DOTBLAZE_TEST_REDIS`, service Redis di CI): queue (retry, gagal, delayed, 4 worker paralel,
  job yang worker-nya mati diambil lagi setelah retry_after), cache, rate limiter lintas instance, key Data Protection lintas instance,
  backplane SignalR lintas dua instance SampleApp.
- Dokumentasi: `docs/cache.md`, `docs/redis.md`, README di root; semua catatan "Not Yet Available" untuk fase 7–10 sudah diganti.

## 11. Setelah Fase 10 ✅

- `docs/compare-with-laravel.md`: tabel fitur Laravel ↔ DotBlaze, fitur yang belum ada berlabel **Not Yet**.
- Parameter middleware: `.Middleware("role:admin,editor")` → `IParameterizedRouteMiddleware.Handle(context, next, string[] parameters)`;
  alias tak dikenal / parameter untuk middleware biasa gagal saat startup; `make:middleware --parameters`.
- Persistent middleware live component: middleware route halaman (dengan parameter) dan cek `.Can` yang lolos disimpan di snapshot
  bertanda tangan, dijalankan ulang di setiap `/_live/update` seolah halaman di-GET lagi (redirect → effect redirect, penolakan lain
  diteruskan statusnya, `.Can` mengambil ulang model). Semua alias persistent secara default kecuali `guest`, `signed`, `csrf`,
  `trim-strings`; `Live.SkipPersistentMiddleware(...)`. Logout tertangkap lebih dulu oleh CSRF (419) karena token terikat login.
- Group middleware `web`/`api`; CSRF pindah dari filter MVC global ke middleware `csrf` di group `web` (419 Page Expired seperti Laravel);
  `trim-strings` (query, form, JSON; kecuali field password); `throttle:max,menit[,prefix]` dan named limiter `RateLimiter.For` + `Limit`,
  limiter `api` default 60/menit; `routes/api.cs` di template dan sample.
- Perbaikan: route sekarang terikat ke tipe controller-nya (route value `dotblaze_controller`), jadi `PostController` dan
  `Api.PostController` bisa berdampingan.

## 12. Backlog (belum dikerjakan, belum ada nomor fase)

Kandidat fase berikutnya, kira-kira menurut kegunaan untuk proyek internal:

1. **DotBlaze.Testing**: `ActingAs(user)`, assertion HTTP fluent (`Post(...).AssertRedirect(...)`, `AssertSessionHasErrors`),
   `RefreshDatabase`, `AssertDatabaseHas`, fake yang ikut ke request di WebApplicationFactory.
2. **Model factory** (`User.Factory().Count(10).Create()`).
3. **Task scheduler** (`schedule:run`, `Schedule.Command(...).Daily()`).
4. Queue lanjutan: job chaining/batching, unique job, job middleware, `afterCommit`; queued listener memilih queue/delay sendiri.
5. Auth lanjutan (paket terpisah): token API (`api` guard ala Sanctum), 2FA, social login.
6. Localization (`__('messages.welcome')`) dan session umum (saat ini hanya flash lewat `TempData`).
7. Broadcasting event (bukan hanya notification), presence/private channel.
8. Maintenance mode (`down`/`up`), middleware `password.confirm`, `cache.headers`.
9. Query builder `DB.Table` lebih lengkap (select kolom, join, orWhere, whereIn, chunk, upsert), `simplePaginate`/cursor pagination,
   bulk update/delete lewat query model, observer class, wildcard listener.
10. Store cache `database`, `Str.Ulid()`, komponen ala Blade (`<x-alert>`), sintaks tag `<live:counter />`, cek persistent middleware
    juga di `/_live/upload`, Tinker, `Process`, dukungan package development.
11. Review API lalu nyatakan stabil, publish paket ke NuGet (rencana setelah Fase 10, belum dilakukan).

