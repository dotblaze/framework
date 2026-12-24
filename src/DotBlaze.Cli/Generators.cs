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
        string[] names = ns.Length > 0 ? [Root, ns, .. parts[..^1]] : [Root, .. parts[..^1]];
        return (Path.Combine([folder, .. parts[..^1], parts[^1] + ".cs"]), string.Join('.', names), parts[^1]);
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
        ["make:auth"] = new("Login, registration, password reset, and email verification (controllers, requests, views, routes)", "make:auth [--force]", [], false, Auth),
        ["make:cast"] = new("Create a value converter cast (one that only changes the value on save with --set)", "make:cast <Name> [--set]", ["set"], true, Cast),
        ["make:class"] = new("Create a class", "make:class <Name>", [], true, c => Plain(c, "class", "")),
        ["make:command"] = new("Create a console command", "make:command <Name> [--command=app:name]", ["command"], true, Command),
        ["make:component"] = new("Create a view component (a Blade file)", "make:component <Name>", [], true, Component),
        ["make:controller"] = new("Create a controller", "make:controller <Name> [--resource] [--model=Post]", ["resource", "model"], true, Controller),
        ["make:enum"] = new("Create an enum", "make:enum <Name>", [], true, c => Plain(c, "enum", "Enums")),
        ["make:exception"] = new("Create an exception (with its own response with --render, its own report with --report)", "make:exception <Name> [--render] [--report]", ["render", "report"], true, Exception),
        ["make:event"] = new("Create an event", "make:event <Name>", [], true, Event),
        ["make:interface"] = new("Create an interface", "make:interface <Name>", [], true, c => Plain(c, "interface", "")),
        ["make:job-middleware"] = new("Create a job middleware", "make:job-middleware <Name>", [], true, JobMiddleware),
        ["make:job"] = new("Create a job (queued unless --sync)", "make:job <Name> [--sync]", ["sync"], true, Job),
        ["make:live"] = new("Create a live component and its view (one file with --inline or --sfc)", "make:live <Name> [--inline|--sfc]", ["inline", "sfc"], true, Live),
        ["make:mail"] = new("Create a mailable (queued with --queued)", "make:mail <Name> [--queued]", ["queued"], true, Mail),
        ["make:notification"] = new("Create a notification (queued unless --sync)", "make:notification <Name> [--sync]", ["sync"], true, Notification),
        ["make:observer"] = new("Create a model observer", "make:observer <Name> [--model=Post]", ["model"], true, Observer),
        ["make:policy"] = new("Create a policy for a model", "make:policy <Name> [--model=Post]", ["model"], true, Policy),
        ["make:listener"] = new("Create an event listener", "make:listener <Name> --event=<Event> [--queued]", ["event", "queued"], true, Listener),
        ["make:middleware"] = new("Create a route middleware (taking parameters with --parameters)", "make:middleware <Name> [--parameters]", ["parameters"], true, Middleware),
        ["make:migration"] = new("Create a migration", "make:migration <name> [--create=table] [--table=table]", ["create", "table"], true, Migration),
        ["make:model"] = new("Create a model (with --migration, --factory)", "make:model <Name> [--migration] [--factory]", ["migration", "factory"], true, Model),
        ["make:factory"] = new("Create a model factory", "make:factory <Name> [--model=User]", ["model"], true, ModelFactory),
        ["make:provider"] = new("Create a service provider", "make:provider <Name>", [], true, Provider),
        ["make:request"] = new("Create a form request", "make:request <Name>", [], true, Request),
        ["make:resource"] = new("Create an API resource for a model", "make:resource <Name> [--model=Post] [--json-api]", ["model", "json-api"], true, Resource),
        ["make:rule"] = new("Create a validation rule", "make:rule <Name>", [], true, Rule),
        ["make:seeder"] = new("Create a seeder", "make:seeder <Name>", [], true, Seeder),
        ["make:test"] = new("Create a test, and the test project if there is none", "make:test <Name> [--unit]", ["unit"], true, Test),
        ["make:view"] = new("Create a view (posts/index)", "make:view <Name>", [], true, View),
    };

    static string ModelOf(MakeContext c, string name, string suffix) => c.Option("model") is { Length: > 0 } m ? m : Regex.Replace(name, suffix + "$", "");
    static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    static bool Cast(MakeContext c)
    {
        var (path, ns, name) = c.Target("app/Casts", "Casts");
        return c.Write(path, c.Flag("set") ? $$"""
            namespace {{ns}};

            // Changes the value before it is saved; reading it changes nothing: [Cast(typeof({{name}}))].
            public sealed class {{name}} : ISetCast
            {
                public object? Set(object? value) => value;
            }

            """ : $$"""
            using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

            namespace {{ns}};

            // Use it on a model property: [Cast(typeof({{name}}))]. The type arguments are the property's type and the column's.
            public sealed class {{name}}() : ValueConverter<string, string>(
                value => value,    // to the database
                stored => stored); // from the database

            """);
    }

    static bool Plain(MakeContext c, string kind, string ns)
    {
        var (path, fullNs, name) = c.Target(ns.Length > 0 ? Path.Combine("app", ns) : "app", ns);
        return c.Write(path, $$"""
            namespace {{fullNs}};

            public {{kind}} {{name}}
            {
            }

            """);
    }

    static bool Component(MakeContext c)
    {
        var parts = c.Name!.Split('/', '\\').Select(p => Naming.Snake(p).Replace('_', '-')).ToArray();
        return c.Write(Path.Combine(["resources", "views", "components", .. parts[..^1], parts[^1] + ".blade.html"]), $$$"""
            {{-- Use it in a view: <x-{{{string.Join('.', parts)}}}>...</x-{{{string.Join('.', parts)}}}> --}}
            @model Component
            <div attributes="{{ Model.Attributes }}">
                {{ Model.Slot }}
            </div>

            """);
    }

    static bool View(MakeContext c) =>
        c.Write(Path.Combine("resources", "views", Path.Combine(c.Name!.Split('/', '\\'))) + ".blade.html", """
            <div>
            </div>

            """);

    static bool Exception(MakeContext c)
    {
        // Not the namespace Exceptions: it would hide the Exceptions facade.
        var (path, ns, name) = c.Target("app/Exceptions", "Errors");
        var interfaces = (c.Flag("report") ? ", IReportableException" : "") + (c.Flag("render") ? ", IRenderableException" : "");
        var members = new List<string>();
        if (c.Flag("report")) members.Add("""
                // Return false to also report it the usual way.
                public Task<bool> Report() => Task.FromResult(false);
            """);
        if (c.Flag("render")) members.Add("""
                // Return null for the default error page.
                public Task<IResult?> Render(HttpContext context) => Task.FromResult<IResult?>(null);
            """);
        return c.Write(path, $"namespace {ns};\n\npublic class {name}(string message) : Exception(message){interfaces}\n{{\n"
            + string.Join("\n\n", members) + (members.Count > 0 ? "\n" : "") + "}\n");
    }

    static bool JobMiddleware(MakeContext c)
    {
        var (path, ns, name) = c.Target("app/Jobs/Middleware", "Jobs.Middleware");
        return c.Write(path, $$"""
            namespace {{ns}};

            // Return it from a job's Middleware() method.
            public class {{name}} : IJobMiddleware
            {
                public async Task Handle(Job job, Func<Task> next)
                {
                    await next();
                }
            }

            """);
    }

    static bool Observer(MakeContext c)
    {
        var (path, ns, name) = c.Target("app/Observers", "Observers");
        var model = ModelOf(c, name, "Observer");
        return c.Write(path, $$"""
            using {{c.Root}}.Models;

            namespace {{ns}};

            // Register it with [ObservedBy(typeof({{name}}))] on {{model}}. Every method is optional: remove those you do not need.
            public class {{name}}
            {
                public Task Created({{model}} {{Camel(model)}})
                {
                    return Task.CompletedTask;
                }

                public Task Updated({{model}} {{Camel(model)}})
                {
                    return Task.CompletedTask;
                }

                public Task Deleted({{model}} {{Camel(model)}})
                {
                    return Task.CompletedTask;
                }
            }

            """);
    }

    static bool Resource(MakeContext c)
    {
        var (path, ns, name) = c.Target("app/Http/Resources", "Resources");
        var model = ModelOf(c, name, "Resource");
        if (c.Flag("json-api")) return c.Write(path, $$"""
            using {{c.Root}}.Models;

            namespace {{ns}};

            // In a controller: return new {{name}}().One({{Camel(model)}}); or .Many(items), or .Page(paginator).
            public class {{name}} : JsonApiResource<{{model}}>
            {
                // Only the fields named here are sent to the client.
                protected override object Attributes({{model}} {{Camel(model)}}) => new
                {
                    {{Camel(model)}}.CreatedAt,
                };

                // What clients may ask for with ?include=, for example: relationships.One(m => m.User, new UserResource());
                protected override void Relationships(JsonApiRelationships<{{model}}> relationships)
                {
                }
            }

            """);
        return c.Write(path, $$"""
            using {{c.Root}}.Models;

            namespace {{ns}};

            // In a controller: Json({{name}}.Json.One({{Camel(model)}})), or .Many(items), or .Page(paginator).
            public static class {{name}}
            {
                // Only the fields named here are sent to the client.
                public static readonly ApiResource<{{model}}> Json = new({{Camel(model)}} => new
                {
                    {{Camel(model)}}.Id,
                });
            }

            """);
    }

    static bool Rule(MakeContext c)
    {
        var (path, ns, name) = c.Target("app/Rules", "Rules");
        var method = name.EndsWith("Rule", StringComparison.Ordinal) && name.Length > 4 ? name[..^4] : name;
        return c.Write(path, $$"""
            using FluentValidation;

            namespace {{ns}};

            // Use it like a built-in rule: r.Field(x => x.Title).{{method}}();
            public static class {{(method == name ? name + "Rule" : name)}}
            {
                public static IRuleBuilderOptions<T, string?> {{method}}<T>(this IRuleBuilder<T, string?> rule) =>
                    rule.Must(value => value is null || value.Length > 0).WithMessage("'{PropertyName}' is not valid.");
            }

            """);
    }

    static bool Test(MakeContext c)
    {
        var app = c.Project;
        var appName = Path.GetFileNameWithoutExtension(app.Path);
        // Tests live next to the application: inside its folder they would be compiled into it.
        var parent = Path.GetDirectoryName(app.Directory.TrimEnd(Path.DirectorySeparatorChar))!;
        var project = Directory.EnumerateDirectories(parent).Order(StringComparer.Ordinal)
            .Where(d => d != app.Directory).SelectMany(d => Directory.EnumerateFiles(d, "*.csproj"))
            .FirstOrDefault(f => File.ReadAllText(f) is var text && text.Contains("xunit", StringComparison.OrdinalIgnoreCase)
                && Regex.IsMatch(text, $@"[/\\""]{Regex.Escape(Path.GetFileName(app.Path))}"""));
        if (project is null)
        {
            project = Path.Combine(parent, appName + ".Tests", appName + ".Tests.csproj");
            if (File.Exists(project))
            {
                c.Error.WriteLine($"{project} exists, but does not reference xunit and {Path.GetFileName(app.Path)}.");
                return false;
            }
            var source = File.ReadAllText(app.Path);
            var testing = Regex.Match(source, "<PackageReference Include=\"DotBlaze\" Version=\"([^\"]+)\"") is { Success: true } package
                ? $"<PackageReference Include=\"DotBlaze.Testing\" Version=\"{package.Groups[1].Value}\" />"
                // An application that uses the framework's source.
                : Regex.Match(source, "<ProjectReference Include=\"([^\"]+)[/\\\\]DotBlaze[/\\\\]DotBlaze.csproj\"") is { Success: true } reference
                    ? $"<ProjectReference Include=\"{Path.GetFullPath(reference.Groups[1].Value, app.Directory)}/DotBlaze.Testing/DotBlaze.Testing.csproj\" />"
                    : "<PackageReference Include=\"DotBlaze.Testing\" Version=\"*\" />";
            if (!c.Write(Path.GetRelativePath(app.Directory, project), $"""
                <Project Sdk="Microsoft.NET.Sdk">

                  <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <IsPackable>false</IsPackable>
                  </PropertyGroup>

                  <ItemGroup>
                    {testing}
                    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
                    <PackageReference Include="xunit" Version="2.9.3" />
                    <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
                  </ItemGroup>

                  <ItemGroup>
                    <ProjectReference Include="../{Path.GetFileName(app.Directory)}/{Path.GetFileName(app.Path)}" />
                    <Using Include="DotBlaze" />
                    <Using Include="DotBlaze.Testing" />
                    <Using Include="Xunit" />
                  </ItemGroup>

                </Project>

                """)) return false;
        }

        var folder = Path.GetRelativePath(app.Directory, Path.GetDirectoryName(project)!);
        var (path, _, name) = c.Target(folder, "Tests");
        var ns = string.Join('.', [Path.GetFileNameWithoutExtension(project), .. c.Name!.Split('/', '\\')[..^1]]);
        return c.Write(path, c.Flag("unit") ? $$"""
            using Xunit;

            namespace {{ns}};

            public class {{name}}
            {
                [Fact]
                public void Example()
                {
                    Assert.True(true);
                }
            }

            """ : $$"""
            using DotBlaze.Testing;
            using Xunit;

            namespace {{ns}};

            public class {{name}}(TestApp<Program> app) : IClassFixture<TestApp<Program>>, IAsyncLifetime
            {
                public Task InitializeAsync() => app.RefreshDatabase();   // before each test
                public Task DisposeAsync() => Task.CompletedTask;

                [Fact]
                public async Task Example()
                {
                    (await app.Client().Get("/")).AssertOk();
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
        if (c.Flag("inline") && c.Flag("sfc"))
        {
            c.Error.WriteLine("Choose one of --inline (a class with an inline template) and --sfc (a single file component).");
            return false;
        }
        var ns = c.Root + ".LiveComponents";
        var view = Naming.Snake(name).Replace('_', '-');
        if (c.Flag("sfc"))
            // One .blade.html file: the build turns the @code block into the class {ns}.{name}.
            return c.Write(Path.Combine("resources", "views", "live", view + ".blade.html"), $$$"""
                {{-- Render it with <live:{{{view}}} />; the layout needs {{ Live.Scripts() }}. The @code block is the class. --}}
                @code {
                    public int Count { get; set; }

                    public void Increment() => Count++;
                }

                <div>
                    <span>{{ Model.Count }}</span>
                    <button type="button" live:click="Increment">+</button>
                </div>

                """);
        if (c.Flag("inline"))
            return c.Write(path, $$$""""
                namespace {{{ns}}};

                // Render it in a view with {{ await Live.Render<{{{name}}}>() }} or <live:{{{view}}} />; the layout needs {{ Live.Scripts() }}.
                // Public properties are its state, public methods are actions (live:click="Increment").
                public class {{{name}}} : LiveComponent
                {
                    public int Count { get; set; }

                    public void Increment() => Count++;

                    // An inline template: properties without Model., @if, @foreach and filters. Return ViewFile("live.{{{view}}}") for a view file.
                    public override LiveView Render() => Html("""
                        <div>
                            <span>{{ Count }}</span>
                            <button type="button" live:click="Increment">+</button>
                        </div>
                        """);
                }

                """");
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
        var imports = Path.Combine(c.Project.Directory, "resources", "views", "_ViewImports.blade.html");
        if (File.Exists(imports) && !File.ReadAllText(imports).Contains($"@using {ns}"))
        {
            File.WriteAllText(imports, $"@using {ns}\n" + File.ReadAllText(imports));
            c.Output.WriteLine("  Updated: resources/views/_ViewImports.blade.html");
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
