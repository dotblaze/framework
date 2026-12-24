using System.Globalization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.FileProviders;

namespace DotBlaze;

/// <summary>
/// DotBlaze application. <c>Application.Create(args).Run()</c> serves HTTP, or runs a console command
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
    /// Build the app: load .env and the config classes (config/*.cs), register MVC and core services,
    /// run every <see cref="Provider"/> in the application assembly (Register, then Boot), then map routes.
    /// </summary>
    public static Application Create(string[] args)
    {
        var command = Commands.IsCommand(args) ? args : null;
        // MCP reserves stdout for protocol frames, including during provider startup.
        if (command is ["mcp:start", ..]) System.Console.SetOut(System.Console.Error);
        // Command arguments (e.g. --queue=emails) must not leak into configuration.
        var builder = WebApplication.CreateBuilder(Bootstrap(command is null ? args : []));
        if (command is ["mcp:start", ..])
            builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
        var root = builder.Environment.ContentRootPath;

        DotEnv.Load(Path.Combine(root, ".env"));
        var appAssembly = Assembly.Load(new AssemblyName(builder.Environment.ApplicationName));
        // Lowest priority: environment variables and CLI arguments can still override (e.g. app__name=...).
        builder.Configuration.Sources.Insert(0, new MemoryConfigurationSource { InitialData = ConfigLoader.Load(appAssembly, builder.Environment) });
        // app.env describes the actual host, including a test host's explicit override.
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["app:env"] = builder.Environment.EnvironmentName });

        AddCore(builder.Services, builder.Configuration, appAssembly, root);
        AddWeb(builder.Services, builder.Configuration, new AppAssembly(appAssembly));
        builder.Services.AddSingleton(new RunMode(Console: command is not null));

        var providers = new AppAssembly(appAssembly).Types(typeof(Provider))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .Select(t => (Provider)Activator.CreateInstance(t)!)
            .ToList();
        foreach (var provider in providers) provider.Register(builder.Services, builder.Configuration);

        var app = builder.Build();
        UsePipeline(app);

        // Providers may use scoped facades while booting, including when scope validation is enabled.
        ServiceScope.Run(app.Services, () =>
        {
            foreach (var provider in providers) provider.Boot(app);
            return Task.CompletedTask;
        }).GetAwaiter().GetResult();
        app.Services.GetRequiredService<RouteRegistry>().Map(app);
        app.MapHub<BroadcastHub>(app.Configuration["broadcasting:path"] ?? "/broadcasting");
        LiveEndpoints.Map(app);
        Dashboard.Map(app);
        app.MapGet("/_dotblaze/echo.js", (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            return Results.Bytes(EchoScript.Content, "text/javascript; charset=utf-8");
        });

        return new Application(app, command);
    }

    internal static WebApplicationOptions Bootstrap(string[] args)
    {
        // Resolve the host's content root before loading .env, without creating a second web host.
        var host = new ConfigurationBuilder()
            .AddEnvironmentVariables("ASPNETCORE_")
            .AddEnvironmentVariables("DOTNET_")
            .AddCommandLine(args).Build();
        var root = host[HostDefaults.ContentRootKey] ?? Directory.GetCurrentDirectory();
        (host as IDisposable)?.Dispose();
        DotEnv.Load(Path.Combine(root, ".env"));
        var environment = Environment.GetEnvironmentVariable("APP_ENV");
        environment = environment?.Trim().ToLowerInvariant() switch
        {
            "local" or "development" => Environments.Development,
            "production" => Environments.Production,
            "staging" => Environments.Staging,
            "testing" => "Testing",
            null or "" => null,
            _ => environment.Trim(),
        };
        return new WebApplicationOptions { Args = args, EnvironmentName = environment };
    }

    public void Run() => RunAsync().GetAwaiter().GetResult();

    public async Task RunAsync()
    {
        if (command is null) await Web.RunAsync();
        else Environment.ExitCode = await Commands.Run(Web.Services, command);
    }

    /// <summary>Services shared by web, console, and tests (no MVC).</summary>
    internal static void AddCore(IServiceCollection services, IConfiguration config, Assembly appAssembly, string contentRoot)
    {
        services.AddSingleton(new AppAssembly(appAssembly));
        // Data Protection (Crypt, the login cookie, CSRF, sessions, signed URLs) uses APP_KEY when it is set, like Laravel:
        // every server with the same key shares the data. Without one, generated keys are kept under storage/ so a
        // restart does not log users out. The application name is fixed so keys still match when the deploy path changes.
        var protection = services.AddDataProtection().SetApplicationName(config["app:name"] ?? appAssembly.GetName().Name!);
        if (!AppKey.Configure(services, config))
            protection.PersistKeysToFileSystem(new DirectoryInfo(config["app:keys_path"] ?? Path.Combine(contentRoot, "storage", "framework", "keys")));
        services.AddHttpContextAccessor();
        services.AddHttpClient();
        services.AddSingleton<Hasher>();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<ContextRepository>();
        services.AddScoped<OnceCache>();
        services.AddScoped<CookieJar>();

        services.AddSingleton<DatabaseConfig>();
        services.AddScoped<DatabaseManager>();
        services.AddScoped<Migrator>();
        services.AddScoped<SchemaChecker>();
        services.AddSingleton<SeederRunner>();

        services.AddSingleton<IEventDispatcher, EventDispatcher>();
        services.AddScoped<QueueManager>();
        services.AddSingleton<QueueRoutes>();
        services.AddScoped<IQueue>(sp => sp.GetRequiredService<QueueManager>());
        services.AddScoped<IBus, BusDispatcher>();
        services.AddScoped<BatchRepository>();
        services.AddSingleton<ScheduleRegistry>();
        services.AddSingleton<ClosureCommands>();
        services.AddSingleton<ScheduleRunner>();
        services.AddSingleton<MaintenanceStore>();
        services.AddSingleton<Translator>();
        services.AddSingleton<SessionStore>();
        services.AddScoped<SessionManager>();
        services.AddSingleton<ChannelRegistry>();
        services.AddSingleton<PresenceStore>();
        services.AddSingleton<ConnectionChannels>();
        services.AddSingleton<Broadcaster>();
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddSingleton<Worker>();
        services.AddSingleton<StorageManager>();

        services.AddSingleton<RouteRegistry>();
        services.AddSingleton<UrlGenerator>();
        services.AddSingleton<AuthOptions>();
        services.AddScoped<AuthManager>();
        services.AddSingleton<GateRegistry>();
        services.AddSingleton<CacheManager>();
        services.AddSingleton<RateLimiterStore>();
        services.AddSingleton<ExceptionHandler>();
        services.AddSingleton<InstrumentationHub>();

        services.AddSingleton<ArrayTransport>();
        services.AddSingleton<MailerRotation>();
        services.AddScoped<IMailer, MailManager>();
        services.AddSingleton<INotificationDispatcher, NotificationSender>();

        services.AddSingleton<LiveRegistry>();
        services.AddSingleton<LiveUploads>();

        // Packages chosen by configuration (e.g. DotBlaze.Redis); registered last so their key store etc. win.
        Packages.Register(services, config);

        // The app's locale is the default culture (jobs, commands); requests start with it too and may change it with
        // Lang.SetLocale. FluentValidation follows the current UI culture, so its messages are translated with it.
        if (config["app:locale"] is { Length: > 0 } locale)
        {
            try { CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo(locale.Replace('_', '-')); }
            catch (CultureNotFoundException) { }
        }
    }

    static void AddWeb(IServiceCollection services, IConfiguration config, AppAssembly app)
    {
        services.AddSingleton<DeveloperExceptionPage>();
        services.AddSingleton<Microsoft.AspNetCore.Diagnostics.IDeveloperPageExceptionFilter>(services => services.GetRequiredService<DeveloperExceptionPage>());
        services.AddControllersWithViews(o =>
            {
                o.ModelBinderProviders.Insert(0, new ModelBinderProvider());
                o.Conventions.Add(new ControllerTypeConvention());
                o.Filters.Add<FlashFilter>();
                o.Filters.Add<GateFilter>();
                o.Filters.Add<FormRequestFilter>();
            })
            .AddApplicationPart(typeof(StaticRouteController).Assembly)
            .AddJsonOptions(o => ModelJson.Configure(o.JsonSerializerOptions))
            .ConfigureApplicationPartManager(manager =>
            {
                // Controllers and compiled views (Razor class libraries) in DotBlaze packages.
                foreach (var assembly in app.Assemblies.Skip(1))
                {
                    if (manager.ApplicationParts.Any(p => p is Microsoft.AspNetCore.Mvc.ApplicationParts.AssemblyPart a && a.Assembly == assembly)) continue;
                    foreach (var part in Microsoft.AspNetCore.Mvc.ApplicationParts.ApplicationPartFactory.GetApplicationPartFactory(assembly).GetApplicationParts(assembly))
                        manager.ApplicationParts.Add(part);
                }
            });

        services.Configure<RazorViewEngineOptions>(o =>
        {
            o.ViewLocationFormats.Clear();
            o.ViewLocationFormats.Add("/resources/views/{1}/{0}.blade.html");
            o.ViewLocationFormats.Add("/resources/views/{0}.blade.html");
            o.ViewLocationFormats.Add("/resources/views/layouts/{0}.blade.html");
            o.ViewLocationExpanders.Add(new PackageViewLocationExpander());
        });

        services.AddAuthentication("Session").AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>("Session", _ => { });
        services.AddAuthorization();
        services.AddSignalR();
        services.AddSingleton<IViewRenderer, ViewRenderer>();
        services.AddSingleton<ViteAssets>();
        services.AddScoped<LiveManager>();
        services.AddSingleton<LiveRouteMatcher>();

        if (config.GetValue("queue:worker", false)) services.AddHostedService<QueueWorkerService>();
    }

    static void UsePipeline(WebApplication app)
    {
        // Debug (app.debug, on by default in Development and Testing): unhandled exceptions show the developer exception page
        // with the stack trace. Otherwise the exception handler below answers with an error page (details stay in the logs).
        var exceptions = app.Services.GetRequiredService<ExceptionHandler>();
        if (exceptions.Debug) app.UseDeveloperExceptionPage();
        app.UseStaticFiles();

        // Laravel's `storage:link`: files on the "public" disk are served under its url (default /storage).
        var publicDisk = app.Services.GetRequiredService<StorageManager>().Disk("public");
        var publicUrl = app.Configuration["filesystems:disks:public:url"] ?? "/storage";
        if (publicDisk is LocalFilesystem local && publicUrl.StartsWith('/'))
        {
            Directory.CreateDirectory(local.Root);
            app.UseStaticFiles(new StaticFileOptions
            {
                RequestPath = publicUrl.TrimEnd('/'), FileProvider = new PhysicalFileProvider(local.Root),
                OnPrepareResponse = file => PublicDiskHeaders.Apply(file.Context.Response.Headers, file.Context.Response.ContentType),
            });
        }

        // HTML forms can only POST: <input name="_method" value="PUT"> overrides the method.
        app.UseHttpMethodOverride(new HttpMethodOverrideOptions { FormFieldName = "_method" });
        app.Use((context, next) => ServiceScope.Use(context.RequestServices, () =>
        {
            Lang.SetLocale(context.RequestServices.GetRequiredService<Translator>().DefaultLocale);   // every request starts in the app's locale
            return next(context);
        }));
        // RequestStarting / RequestHandled for monitoring (Telescope, Pulse); outside the exception handler, so the status is final.
        app.Use(async (context, next) =>
        {
            if (Instrumentation.For<RequestStarting>() is null && Instrumentation.For<RequestHandled>() is null)
            {
                await next(context);
                return;
            }
            Instrumentation.Emit(new RequestStarting(context));
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            Exception? failure = null;
            context.Features.Set(new RequestExceptionFeature());
            try { await next(context); }
            catch (Exception e) { failure = e; throw; }
            finally
            {
                failure ??= context.Features.Get<RequestExceptionFeature>()?.Exception;
                Instrumentation.Emit(new RequestHandled(context, System.Diagnostics.Stopwatch.GetElapsedTime(started), failure));
            }
        });
        // The session is loaded lazily and saved before the response starts; save again if it changed after that.
        app.Use(async (context, next) =>
        {
            await next(context);
            await context.RequestServices.GetRequiredService<SessionManager>().Save();
        });
        // Exceptions → error responses (errors/{status} views, JSON for API requests), reported through Exceptions.Report.
        app.Use((context, next) => exceptions.Handle(context, () => next(context)));
        // Maintenance mode (`dotblaze down`): after static files, so the 503 page can still load its assets.
        app.Use((context, next) => MaintenanceMiddleware.Handle(context, () => next(context)));
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.Use((context, next) => RouteMiddlewarePipeline.Run(context, () => next(context)));
    }
}
