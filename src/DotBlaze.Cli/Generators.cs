using System.Text.RegularExpressions;
using DotBlaze.Support;

namespace DotBlaze.Cli;

/// <summary>Parsed <c>make:*</c> input: the name argument and the options.</summary>
internal sealed class MakeContext(AppProject project, string? name, Dictionary<string, string?> options, TextWriter output, TextWriter error)
{
    public AppProject Project => project;
    public string Root => project.RootNamespace;
    public string? Name => name;
    public TextWriter Output => output;
    public TextWriter Error => error;

    public bool Flag(string option) => options.ContainsKey(option);
    public string? Option(string option) => options.GetValueOrDefault(option);

    /// <summary>"Admin/UserController" in app/Http/Controllers → (path, "X.Controllers.Admin", "UserController").</summary>
    public (string Path, string Namespace, string Class) Target(string folder, string ns)
    {
        var parts = name!.Split('/', '\\');
        var subNs = string.Concat(parts[..^1].Select(p => "." + p));
        return (Path.Combine([folder, .. parts[..^1], parts[^1] + ".cs"]), $"{Root}.{ns}{subNs}", parts[^1]);
    }

    /// <summary>Writes a file under the app folder; refuses to overwrite unless --force.</summary>
    public bool Write(string relativePath, string content)
    {
        var full = Path.Combine(project.Directory, relativePath);
        if (File.Exists(full) && !Flag("force"))
        {
            error.WriteLine($"{relativePath.Replace('\\', '/')} already exists. Use --force to overwrite it.");
            return false;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content.ReplaceLineEndings("\n"));
        output.WriteLine($"  Created: {relativePath.Replace('\\', '/')}");
        return true;
    }
}

internal sealed partial record Generator(string Description, string Usage, string[] Options, bool NeedsName, Func<MakeContext, bool> Make)
{
    static readonly Dictionary<string, string> Shortcuts = new() { ["f"] = "force", ["m"] = "migration", ["r"] = "resource" };

    public int Run(AppProject project, string[] args, TextWriter output, TextWriter error)
    {
        if (args is ["--help"] or ["-h"])
        {
            output.WriteLine($"{Description}\nUsage: {Usage}");
            return 0;
        }

        string? name = null;
        var options = new Dictionary<string, string?>();
        foreach (var arg in args)
        {
            if (arg.StartsWith('-'))
            {
                var body = arg.TrimStart('-');
                var eq = body.IndexOf('=');
                var key = eq < 0 ? body : body[..eq];
                key = Shortcuts.GetValueOrDefault(key, key);
                if (key != "force" && !Options.Contains(key))
                {
                    error.WriteLine($"Unknown option '{arg}'.\nUsage: {Usage}");
                    return 1;
                }
                options[key] = eq < 0 ? null : body[(eq + 1)..];
            }
            else if (name is null) name = arg;
            else
            {
                error.WriteLine($"Unexpected argument '{arg}'.\nUsage: {Usage}");
                return 1;
            }
        }

        if (NeedsName && (name is null || !ValidName().IsMatch(name)))
        {
            error.WriteLine(name is null ? $"Missing name.\nUsage: {Usage}" : $"'{name}' is not a valid name: use letters, digits, and _ (folders with /).");
            return 1;
        }
        return Make(new MakeContext(project, name, options, output, error)) ? 0 : 1;
    }

    // C# identifiers, optionally with subfolders: no "..", no absolute paths.
    [GeneratedRegex(@"^([A-Za-z_][A-Za-z0-9_]*[/\\])*[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex ValidName();
}

internal static partial class Generators
{
    public static readonly Dictionary<string, Generator> All = new()
    {
        ["make:agent"] = new("Create an AI agent (requires DotBlaze.AI)", "make:agent <Name> [--structured]", ["structured"], true, Agent),
        ["make:agent-middleware"] = new("Create AI agent middleware (requires DotBlaze.AI)", "make:agent-middleware <Name>", [], true, AgentMiddleware),
        ["make:tool"] = new("Create an AI function tool (requires DotBlaze.AI)", "make:tool <Name>", [], true, Tool),
        ["make:auth"] = new("Login, registration, password reset, and email verification (controllers, requests, views, routes)", "make:auth [--force]", [], false, Auth),
        ["make:command"] = new("Create a console command", "make:command <Name> [--command=app:name]", ["command"], true, Command),
        ["make:controller"] = new("Create a controller", "make:controller <Name> [--resource] [--model=Post]", ["resource", "model"], true, Controller),
        ["make:event"] = new("Create an event", "make:event <Name>", [], true, Event),
        ["make:job"] = new("Create a job (queued unless --sync)", "make:job <Name> [--sync]", ["sync"], true, Job),
        ["make:live"] = new("Create a live component and its view", "make:live <Name>", [], true, Live),
        ["make:mail"] = new("Create a mailable (queued with --queued)", "make:mail <Name> [--queued]", ["queued"], true, Mail),
        ["make:notification"] = new("Create a notification (queued unless --sync)", "make:notification <Name> [--sync]", ["sync"], true, Notification),
        ["make:policy"] = new("Create a policy for a model", "make:policy <Name> [--model=Post]", ["model"], true, Policy),
        ["make:listener"] = new("Create an event listener", "make:listener <Name> --event=<Event> [--queued]", ["event", "queued"], true, Listener),
        ["make:middleware"] = new("Create a route middleware (taking parameters with --parameters)", "make:middleware <Name> [--parameters]", ["parameters"], true, Middleware),
        ["make:migration"] = new("Create a migration", "make:migration <name> [--create=table] [--table=table]", ["create", "table"], true, Migration),
        ["make:model"] = new("Create a model (with --migration, --factory)", "make:model <Name> [--migration] [--factory]", ["migration", "factory"], true, Model),
        ["make:factory"] = new("Create a model factory", "make:factory <Name> [--model=User]", ["model"], true, ModelFactory),
        ["make:provider"] = new("Create a service provider", "make:provider <Name>", [], true, Provider),
        ["make:request"] = new("Create a form request", "make:request <Name>", [], true, Request),
        ["make:seeder"] = new("Create a seeder", "make:seeder <Name>", [], true, Seeder),
    };

    static bool Agent(MakeContext c)
    {
        var (path, ns, name) = c.Target("app/Ai/Agents", "Ai.Agents");
        if (c.Flag("structured"))
            return c.Write(path, $$"""
                using System.ComponentModel;
                using DotBlaze.ArtificialIntelligence;

                namespace {{ns}};

                public sealed class {{name}} : Agent<{{name}}>
                {
                    public override string Instructions { get; init; } = "You are a helpful assistant.";

                    /// <summary>The structured output. Its JSON Schema is sent to the provider.</summary>
                    public sealed record Result(
                        [property: Description("A concise answer.")] string Answer,
                        [property: Description("A score from 1 to 10.")] int Score);

                    public async Task<Result> Ask(string prompt, CancellationToken cancellationToken = default) =>
                        (await Structured<Result>(prompt, cancellationToken: cancellationToken)).Value;
                }

                """);
        return c.Write(path, $$"""
            using DotBlaze.ArtificialIntelligence;

            namespace {{ns}};

            public sealed class {{name}} : Agent<{{name}}>
            {
                public override string Instructions { get; init; } = "You are a helpful assistant.";
            }

            """);
    }

    static bool AgentMiddleware(MakeContext c)
    {
        var (path, ns, name) = c.Target("app/Ai/Middleware", "Ai.Middleware");
        return c.Write(path, $$"""
            using System.Runtime.CompilerServices;
            using Microsoft.Extensions.AI;

            namespace {{ns}};

            /// <summary>Wraps an agent's tool loop. Return it from Agent.Middleware(): inner => new {{name}}(inner).</summary>
            public sealed class {{name}}(IChatClient inner) : DelegatingChatClient(inner)
            {
                public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
                    ChatOptions? options = null, CancellationToken cancellationToken = default)
                {
                    // Before the agent runs.
                    var response = await base.GetResponseAsync(messages, options, cancellationToken);
                    // After the agent responds.
                    return response;
                }

                public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
                    ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
                {
                    await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken))
                        yield return update;
                }
            }

            """);
    }

    static bool Tool(MakeContext c)
    {
        var (path, ns, name) = c.Target("app/Ai/Tools", "Ai.Tools");
        return c.Write(path, $$"""
            using System.ComponentModel;

            namespace {{ns}};

            public sealed class {{name}}
            {
                [Description("Describe what this tool does.")]
                public string Handle([Description("The input to process.")] string input)
                {
                    ArgumentException.ThrowIfNullOrWhiteSpace(input);
                    return input;
                }
            }

            """);
    }

    static bool Command(MakeContext c)
    {
        var (path, ns, name) = c.Target("app/Commands", "Commands");
        var signature = c.Option("command") ?? "app:" + Naming.Snake(Regex.Replace(name, "Command$", "")).Replace('_', '-');
        return c.Write(path, $$"""
            namespace {{ns}};

            public class {{name}} : Command
            {
                public override string Signature => "{{signature}}";
                public override string Description => "";

                public override Task<int> Handle()
                {
                    return Task.FromResult(0);
                }
            }

            """);
    }

    static bool Controller(MakeContext c)
    {
        var (path, ns, name) = c.Target("app/Http/Controllers", "Controllers");
        if (!c.Flag("resource") && c.Option("model") is null)
            return c.Write(path, $$"""
                using Microsoft.AspNetCore.Mvc;

                namespace {{ns}};

                public class {{name}} : BaseController
                {
                    public IActionResult Index() => View();
                }

                """);

        var model = c.Option("model");
        if (model is null)
        {
            // PostController → Post, when that model exists.
            var guess = Regex.Replace(name, "Controller$", "");
            if (File.Exists(Path.Combine(c.Project.Directory, "app", "Models", guess + ".cs"))) model = guess;
        }

        if (model is null)
            return c.Write(path, $$"""
                using Microsoft.AspNetCore.Mvc;

                namespace {{ns}};

                public class {{name}} : BaseController
                {
                    public IActionResult Index() => View();

                    public IActionResult Create() => View();

                    // Take a FormRequest parameter to validate the input.
                    public IActionResult Store() => Back();

                    public IActionResult Show(long id) => View();

                    public IActionResult Edit(long id) => View();

                    public IActionResult Update(long id) => Back();

                    public IActionResult Destroy(long id) => Back();
                }

                """);

        var variable = char.ToLowerInvariant(model[0]) + model[1..];
        return c.Write(path, $$"""
            using Microsoft.AspNetCore.Mvc;
            using {{c.Root}}.Models;

            namespace {{ns}};

            public class {{name}} : BaseController
            {
                public async Task<IActionResult> Index() => View(await {{model}}.All());

                public IActionResult Create() => View(new {{model}}());

                // Take a FormRequest parameter to validate the input.
                public IActionResult Store() => Back();

                public IActionResult Show({{model}} {{variable}}) => View({{variable}});

                public IActionResult Edit({{model}} {{variable}}) => View({{variable}});

                public IActionResult Update({{model}} {{variable}}) => Back();

                public async Task<IActionResult> Destroy({{model}} {{variable}})
                {
                    await {{variable}}.Delete();
                    return Back();
                }
            }

            """);
    }

    static bool Event(MakeContext c)
    {
        var (path, ns, name) = c.Target("app/Events", "Events");
        return c.Write(path, $$"""
            namespace {{ns}};

            // Add the event's data as parameters, e.g. `public record OrderShipped(long OrderId) : IEvent;`.
            public record {{name}} : IEvent;

            """);
    }

    static bool Job(MakeContext c)
    {
        var (path, ns, name) = c.Target("app/Jobs", "Jobs");
        return c.Write(path, $$"""
            namespace {{ns}};

            // Public settable properties are the job's payload; models are stored by id and fetched again.
            public class {{name}} : Job{{(c.Flag("sync") ? "" : ", IShouldQueue")}}
            {
                public override Task Handle()
                {
                    return Task.CompletedTask;
                }
            }

            """);
    }

    static bool Listener(MakeContext c)
    {
        if (c.Option("event") is not { Length: > 0 } evt)
        {
            c.Error.WriteLine("Missing --event=<Event>: the event this listener handles.");
            return false;
        }
        var (path, ns, name) = c.Target("app/Listeners", "Listeners");
        return c.Write(path, $$"""
            using {{c.Root}}.Events;

            namespace {{ns}};

            public class {{name}} : Listener<{{evt}}>{{(c.Flag("queued") ? ", IShouldQueue" : "")}}
            {
                public override Task Handle({{evt}} e)
                {
                    return Task.CompletedTask;
                }
            }

            """);
    }

    static bool Live(MakeContext c)
    {
        var (path, _, name) = c.Target("app/Live", "LiveComponents");
        if (c.Name!.Contains('/') || c.Name.Contains('\\'))
        {
            c.Error.WriteLine("Live components are found by class name: create them directly in app/Live (no subfolders).");
            return false;
        }
        var ns = c.Root + ".LiveComponents";
        var view = Naming.Snake(name).Replace('_', '-');
        if (!c.Write(path, $$$"""
            namespace {{{ns}}};

            // Render it in a view with {{ await Live.Render<{{{name}}}>() }} or <live:{{{view}}} />; the layout needs {{ Live.Scripts() }}.
            // Public properties are its state, public methods are actions (live:click="Increment").
            public class {{{name}}} : LiveComponent
            {
                public int Count { get; set; }

                public void Increment() => Count++;
            }

            """)) return false;
        if (!c.Write(Path.Combine("resources", "views", "live", view + ".blade.html"), $$$"""
            @model {{{name}}}
            <div>
                <span>{{ Model.Count }}</span>
                <button type="button" live:click="Increment">+</button>
            </div>

            """)) return false;

        // Views need the component namespace once.
        var imports = Path.Combine(c.Project.Directory, "resources", "views", "_ViewImports.cshtml");
        if (File.Exists(imports) && !File.ReadAllText(imports).Contains($"@using {ns}"))
        {
            File.WriteAllText(imports, $"@using {ns}\n" + File.ReadAllText(imports));
            c.Output.WriteLine("  Updated: resources/views/_ViewImports.cshtml");
        }
        return true;
    }

    static bool Mail(MakeContext c)
    {
        var (path, ns, name) = c.Target("app/Mail", "Mail");
        return c.Write(path, $$"""
            namespace {{ns}};

            // Send it with: await Mail.To(user).Send(new {{name}} { ... });
            // Public settable properties are its data (models are stored by id when it is queued).
            public class {{name}} : Mailable{{(c.Flag("queued") ? ", IShouldQueue" : "")}}
            {
                public override MailMessage Build() => new MailMessage()
                    .Subject("{{Humanize(name)}}")
                    .Line("The introduction to the email.")
                    .Action("Get started", "/")
                    .Line("Thank you for using our application!");
            }

            """);
    }

    static bool Notification(MakeContext c)
    {
        var (path, ns, name) = c.Target("app/Notifications", "Notifications");
        return c.Write(path, $$"""
            namespace {{ns}};

            // Send it with: await user.Notify(new {{name}} { ... });
            // Public settable properties are its data (models are stored by id when it is queued).
            public class {{name}} : Notification{{(c.Flag("sync") ? "" : ", IShouldQueue")}}
            {
                public override string[] Via(object notifiable) => ["mail", "database"];

                public override MailMessage ToMail(object notifiable) => new MailMessage()
                    .Line("The introduction to the notification.")
                    .Action("Notification Action", URL.To("/"))
                    .Line("Thank you for using our application!");

                public override object ToArray(object notifiable) => new { };
            }

            """);
    }

    static bool Policy(MakeContext c)
    {
        var (path, ns, name) = c.Target("app/Policies", "Policies");
        var model = c.Option("model") ?? Regex.Replace(name, "Policy$", "");
        var variable = char.ToLowerInvariant(model[0]) + model[1..];
        return c.Write(path, $$"""
            using {{c.Root}}.Models;

            namespace {{ns}};

            // Found automatically for {{model}}: Gate.Allows("update", {{variable}}), Authorize("update", {{variable}}) in a controller,
            // .Can("update", "{{variable}}") on a route, or await Can("update", Model) in a view.
            public class {{name}} : Policy<{{model}}>
            {
                public bool ViewAny(User? user) => true;

                public bool View(User? user, {{model}} {{variable}}) => true;

                public bool Create(User user) => true;

                public bool Update(User user, {{model}} {{variable}}) => false;

                public bool Delete(User user, {{model}} {{variable}}) => false;
            }

            """);
    }

    static string Humanize(string name) => Regex.Replace(name, "(?<=[a-z0-9])([A-Z])", " $1");

    static bool Middleware(MakeContext c)
    {
        var (path, ns, name) = c.Target("app/Http/Middleware", "Middleware");
        var code = c.Flag("parameters")
            ? $$"""
            namespace {{ns}};

            // Give it an alias in a provider's Boot: Route.AliasMiddleware<{{name}}>("name");
            // Parameters come after the alias: .Middleware("name:a,b") → parameters = ["a", "b"].
            public class {{name}} : IParameterizedRouteMiddleware
            {
                public async Task Handle(HttpContext context, Func<Task> next, string[] parameters)
                {
                    await next();
                }
            }

            """
            : $$"""
            namespace {{ns}};

            // Give it an alias in a provider's Boot: Route.AliasMiddleware<{{name}}>("name");
            public class {{name}} : IRouteMiddleware
            {
                public async Task Handle(HttpContext context, Func<Task> next)
                {
                    await next();
                }
            }

            """;
        if (!c.Write(path, code)) return false;
        c.Output.WriteLine($"  Register an alias in a provider's Boot: Route.AliasMiddleware<{name}>(\"name\");");
        return true;
    }

    static bool Migration(MakeContext c)
    {
        var name = Naming.Snake(c.Name!.Replace('/', '_').Replace('\\', '_'));
        string? create = c.Option("create"), table = c.Option("table");
        if (create is null && table is null)
        {
            if (CreateTable().Match(name) is { Success: true } m) create = m.Groups[1].Value;
            else if (ChangeTable().Match(name) is { Success: true } t) table = t.Groups[1].Value;
        }

        var body = create is not null
            ? $$"""
                public override void Up() => Schema.Create("{{create}}", t =>
                {
                    t.Id();
                    t.Timestamps();
                });

                public override void Down() => Schema.DropIfExists("{{create}}");
            """
            : table is not null
            ? $$"""
                public override void Up() => Schema.Table("{{table}}", t =>
                {
                });

                public override void Down() => Schema.Table("{{table}}", t =>
                {
                });
            """
            : """
                public override void Up()
                {
                }

                public override void Down()
                {
                }
            """;

        var className = string.Concat(name.Split('_', StringSplitOptions.RemoveEmptyEntries).Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
        return c.Write(Path.Combine("database", "migrations", className + ".cs"), $$"""
            namespace {{c.Root}}.Database.Migrations;

            [Migration("{{DateTime.Now:yyyy_MM_dd_HHmmss}}_{{name}}")]
            public class {{className}} : Migration
            {
            {{body}}
            }

            """);
    }

    [GeneratedRegex(@"^create_(\w+)_table$")]
    private static partial Regex CreateTable();

    [GeneratedRegex(@"_(?:to|from|in)_(\w+)_table$")]
    private static partial Regex ChangeTable();

    static bool Model(MakeContext c)
    {
        var (path, ns, name) = c.Target("app/Models", "Models");
        if (!c.Write(path, $$"""
            namespace {{ns}};

            public class {{name}} : Model<{{name}}>
            {
                public long Id { get; set; }
                public DateTime? CreatedAt { get; set; }
                public DateTime? UpdatedAt { get; set; }
            }

            """)) return false;
        var force = c.Flag("force") ? new Dictionary<string, string?> { ["force"] = null } : [];
        if (c.Flag("factory") && !ModelFactory(new MakeContext(c.Project, name + "Factory", new(force) { ["model"] = name }, c.Output, c.Error))) return false;
        if (!c.Flag("migration")) return true;
        var table = Naming.Plural(Naming.Snake(name));
        return Migration(new MakeContext(c.Project, $"create_{table}_table", force, c.Output, c.Error));
    }

    static bool ModelFactory(MakeContext c)
    {
        var (path, ns, name) = c.Target("database/factories", "Database.Factories");
        var model = c.Option("model") is { Length: > 0 } m ? m : Regex.Replace(name, "Factory$", "");
        return c.Write(path, $$"""
            using {{c.Root}}.Models;

            namespace {{ns}};

            // await {{model}}.Factory().Create();  await {{model}}.Factory().CreateMany(10);
            public class {{name}} : Factory<{{model}}>
            {
                public override {{model}} Definition() => new()
                {
                    // Name = Faker.Name.FullName(),
                };
            }

            """);
    }

    static bool Provider(MakeContext c)
    {
        var (path, ns, name) = c.Target("app/Providers", "Providers");
        return c.Write(path, $$"""
            namespace {{ns}};

            // Providers are discovered automatically.
            public class {{name}} : Provider
            {
                public override void Register(IServiceCollection services, IConfiguration config)
                {
                }

                public override void Boot(WebApplication app)
                {
                }
            }

            """);
    }

    static bool Request(MakeContext c)
    {
        var (path, ns, name) = c.Target("app/Http/Requests", "Requests");
        return c.Write(path, $$"""
            using FluentValidation;

            namespace {{ns}};

            public class {{name}} : FormRequest<{{name}}>
            {
                // public string Title { get; set; } = "";

                public override void Rules(RuleSet<{{name}}> r)
                {
                    // r.Field(x => x.Title).NotEmpty().MaximumLength(255);
                }
            }

            """);
    }

    static bool Seeder(MakeContext c)
    {
        var (path, ns, name) = c.Target("database/seeders", "Database.Seeders");
        return c.Write(path, $$"""
            namespace {{ns}};

            // Run with `dotblaze db:seed --class={{name}}`, or call it from DatabaseSeeder.
            public class {{name}} : Seeder
            {
                public override Task Run()
                {
                    return Task.CompletedTask;
                }
            }

            """);
    }

    static bool Auth(MakeContext c)
    {
        var assembly = typeof(Generators).Assembly;
        var files = assembly.GetManifestResourceNames().Where(r => r.StartsWith("auth/")).Order(StringComparer.Ordinal).ToList();

        // All or nothing: check every target before writing any.
        var existing = files.Select(f => f["auth/".Length..]).Where(f => File.Exists(Path.Combine(c.Project.Directory, f))).ToList();
        if (existing.Count > 0 && !c.Flag("force"))
        {
            c.Error.WriteLine($"These files already exist: {string.Join(", ", existing)}. Use --force to overwrite them.");
            return false;
        }

        foreach (var resource in files)
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
            var content = reader.ReadToEnd()
                .Replace("SampleApp.", c.Root + ".")
                .Replace("const string Home = \"/posts\";", "const string Home = \"/\";");
            if (!c.Write(resource["auth/".Length..], content)) return false;
        }

        // Register the routes after the web routes.
        var provider = Path.Combine(c.Project.Directory, "app", "Providers", "RouteServiceProvider.cs");
        var source = File.Exists(provider) ? File.ReadAllText(provider) : "";
        if (source.Contains("AuthRoutes.Map();")) { }
        else if (WebMap().Match(source) is { Success: true } m)
        {
            File.WriteAllText(provider, source.Insert(m.Index + m.Length, $"\n{m.Groups[1].Value}AuthRoutes.Map();"));
            c.Output.WriteLine("  Updated: app/Providers/RouteServiceProvider.cs");
        }
        else c.Output.WriteLine("  Call AuthRoutes.Map() where you register your routes.");

        c.Output.WriteLine("""
              Require a verified email on routes with the "verified" middleware: Route.Middleware("auth", "verified").Group(...).
              Reset and verification links are emailed: configure config/Mail.cs and app.url.
              Add the links to your layout, for example:
                @if (Auth.Check()) { <form method="post" action="@Route("logout")">@Csrf()<button>Log out</button></form> }
                else { <a href="@Route("login")">Log in</a> <a href="@Route("register")">Register</a> }
            """);
        return true;
    }

    [GeneratedRegex(@"([ \t]*)Web\.Map\(\);")]
    private static partial Regex WebMap();
}
