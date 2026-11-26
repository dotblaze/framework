using System.Globalization;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.FileProviders;

namespace Rakit;

/// <summary>
/// Rakit application. <c>Application.Create(args).Run()</c> serves HTTP, or runs a console command
/// when the first argument is a command name (e.g. <c>dotnet run -- migrate</c>), like Laravel's artisan.
/// </summary>
public sealed class Application
{
    readonly string[]? command;

    Application(WebApplication web, string[]? command)
    {
        Web = web;
        this.command = command;
    }

    public WebApplication Web { get; }

    /// <summary>
    /// Build the app: load .env and config/*.json, register MVC and core services,
    /// run every <see cref="Provider"/> in the application assembly (Register, then Boot), then map routes.
    /// </summary>
    public static Application Create(string[] args)
    {
        var command = Commands.IsCommand(args) ? args : null;
        // Command arguments (e.g. --queue=emails) must not leak into configuration.
        var builder = WebApplication.CreateBuilder(command is null ? args : []);
        var root = builder.Environment.ContentRootPath;

        DotEnv.Load(Path.Combine(root, ".env"));
        // Lowest priority: environment variables and CLI arguments can still override (e.g. app__name=...).
        builder.Configuration.Sources.Insert(0, new MemoryConfigurationSource { InitialData = ConfigLoader.Load(Path.Combine(root, "config")) });

        var appAssembly = Assembly.Load(new AssemblyName(builder.Environment.ApplicationName));
        AddCore(builder.Services, builder.Configuration, appAssembly);
        AddWeb(builder.Services, builder.Configuration);

        var providers = new AppAssembly(appAssembly).Types(typeof(Provider))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .Select(t => (Provider)Activator.CreateInstance(t)!)
            .ToList();
        foreach (var provider in providers) provider.Register(builder.Services, builder.Configuration);

        var app = builder.Build();
        UsePipeline(app);

        // Providers may use facades (Route, Event.Listen, Config) while booting: give them the root scope.
        ServiceScope.Use(app.Services, () =>
        {
            foreach (var provider in providers) provider.Boot(app);
            return Task.CompletedTask;
        }).GetAwaiter().GetResult();
        app.Services.GetRequiredService<RouteRegistry>().Map(app);

        return new Application(app, command);
    }

    public void Run() => RunAsync().GetAwaiter().GetResult();

    public async Task RunAsync()
    {
        if (command is null) await Web.RunAsync();
        else Environment.ExitCode = await Commands.Run(Web.Services, command);
    }

    /// <summary>Services shared by web, console, and tests (no MVC).</summary>
    internal static void AddCore(IServiceCollection services, IConfiguration config, Assembly appAssembly)
    {
        services.AddSingleton(new AppAssembly(appAssembly));
        services.AddDataProtection();
        services.AddHttpContextAccessor();
        services.AddHttpClient();
        services.AddSingleton<Hasher>();

        services.AddSingleton<DatabaseConfig>();
        services.AddScoped<DatabaseManager>();
        services.AddScoped<Migrator>();
        services.AddScoped<SchemaChecker>();

        services.AddSingleton<IEventDispatcher, EventDispatcher>();
        services.AddScoped<IQueue, QueueManager>();
        services.AddSingleton<Worker>();
        services.AddSingleton<StorageManager>();

        services.AddSingleton<RouteRegistry>();
        services.AddSingleton<AuthOptions>();
        services.AddScoped<AuthManager>();

        if (config["app:locale"] is { Length: > 0 } locale)
            FluentValidation.ValidatorOptions.Global.LanguageManager.Culture = new CultureInfo(locale);
    }

    static void AddWeb(IServiceCollection services, IConfiguration config)
    {
        services.AddControllersWithViews(o =>
            {
                o.ModelBinderProviders.Insert(0, new ModelBinderProvider());
                o.Filters.Add<FormRequestFilter>();
                o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
            })
            .AddJsonOptions(o => ModelJson.Configure(o.JsonSerializerOptions));

        services.Configure<RazorViewEngineOptions>(o =>
        {
            o.ViewLocationFormats.Clear();
            o.ViewLocationFormats.Add("/resources/views/{1}/{0}.cshtml");
            o.ViewLocationFormats.Add("/resources/views/{0}.cshtml");
            o.ViewLocationFormats.Add("/resources/views/layouts/{0}.cshtml");
        });

        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
        {
            o.Cookie.Name = ".rakit.auth";
            o.LoginPath = config["auth:login"] ?? "/login";
            o.ExpireTimeSpan = TimeSpan.FromMinutes(config.GetValue("auth:lifetime", 120));
            o.SlidingExpiration = true;
        });
        services.AddAuthorization();

        if (config.GetValue("queue:worker", false)) services.AddHostedService<QueueWorkerService>();
    }

    static void UsePipeline(WebApplication app)
    {
        if (!app.Environment.IsDevelopment()) app.UseExceptionHandler("/error");
        app.UseStaticFiles();

        // Laravel's `storage:link`: files on the "public" disk are served under /storage.
        var publicDisk = app.Services.GetRequiredService<StorageManager>().Disk("public");
        if (publicDisk is LocalFilesystem local)
        {
            Directory.CreateDirectory(local.Root);
            app.UseStaticFiles(new StaticFileOptions { RequestPath = "/storage", FileProvider = new PhysicalFileProvider(local.Root) });
        }

        // HTML forms can only POST: <input name="_method" value="PUT"> overrides the method.
        app.UseHttpMethodOverride(new HttpMethodOverrideOptions { FormFieldName = "_method" });
        app.Use((context, next) => ServiceScope.Use(context.RequestServices, () => next(context)));
        app.Use(async (context, next) =>
        {
            try { await next(context); }
            catch (ModelNotFoundException) when (!context.Response.HasStarted)
            {
                context.Response.Clear();
                context.Response.StatusCode = StatusCodes.Status404NotFound;
            }
        });
        app.UseRouting();
        app.UseAuthentication();
        app.Use(async (context, next) =>
        {
            await context.RequestServices.GetRequiredService<AuthManager>().LoadUser(context);
            await next(context);
        });
        app.UseAuthorization();
        app.Use((context, next) => RouteMiddlewarePipeline.Run(context, () => next(context)));
    }
}
