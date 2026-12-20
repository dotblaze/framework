namespace DotBlaze.Cli;

internal static partial class Generators
{
    internal static readonly string[] SpaClients = ["vue", "react", "inertia-vue", "inertia-react"];

    internal static int Spa(AppProject project, string client, TextWriter output, TextWriter error)
    {
        if (!SpaClients.Contains(client)) return 1;
        var context = new MakeContext(project, null, [], output, error);
        var assembly = typeof(Generators).Assembly;
        string Read(string name)
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream("spa/" + name)!);
            return reader.ReadToEnd().Replace("SampleApp.", context.Root + ".");
        }
        var routes = Path.Combine(project.Directory, "routes/web.cs");
        const string home = "Route.Get<HomeController>(\"/\", c => c.Index).Name(\"home\");";
        var source = File.ReadAllText(routes);
        if (!source.Contains(home)) { error.WriteLine("SPA setup needs a fresh dotblaze-app template."); return 1; }
        var files = new Dictionary<string, string>
        {
            ["app/Http/Controllers/VisitController.cs"] = Read("VisitController.cs")
                .Replace("client is \"vue\" or \"react\" or \"inertia-vue\" or \"inertia-react\"", $"client == \"{client}\""),
            ["app/Policies/PostPolicy.cs"] = Read("PostPolicy.cs"),
            ["app/Models/Post.cs"] = $$"""
                namespace {{context.Root}}.Models;

                public sealed class Post : Model<Post>
                {
                    public long Id { get; set; }
                    public long UserId { get; set; }
                    [Fillable] public string Title { get; set; } = "";
                    [Fillable] public string Body { get; set; } = "";
                }
                """,
            ["database/migrations/CreatePosts.cs"] = $$"""
                namespace {{context.Root}}.Database.Migrations;

                [Migration("2026_12_23_000002_posts")]
                public sealed class CreatePosts : Migration
                {
                    public override void Up() => Schema.Create("posts", t =>
                    {
                        t.Id();
                        t.ForeignId("user_id").Constrained("users");
                        t.String("title");
                        t.Text("body");
                    });
                    public override void Down() => Schema.DropIfExists("posts");
                }
                """,
            ["client/build.js"] = Read("build.js").Replace("['vue', 'react', 'inertia-vue', 'inertia-react']", $"['{client}']").Replace("../SampleApp/wwwroot/", "../wwwroot/"),
            ["client/posts.css"] = Read("posts.css"),
            ["client/posts.js"] = Read("posts.js").Replace("href: '/settings'", "href: '/profile'"),
            ["client/" + client + ".js"] = Read(client + ".js"),
            ["client/package.json"] = Read("package.json"),
            ["client/package-lock.json"] = Read("package-lock.json"),
            ["resources/views/profile.blade.html"] = """
                @extends('layouts.app')
                @section('title', 'Profile')
                @section('content')
                    <h1>Profile</h1>
                    <p>{{ DotBlaze.Auth.User<APP.Models.User>()!.Name }}</p>
                    <p>{{ DotBlaze.Auth.User<APP.Models.User>()!.Email }}</p>
                    <a href="/">Back to posts</a>
                @endsection
                """.Replace("APP.", context.Root + ".")
        };
        if (client.StartsWith("inertia-")) files["client/inertia.js"] = Read("inertia.js");
        if (files.Keys.Any(key => File.Exists(Path.Combine(project.Directory, key)))) return 1;
        if (!Auth(context)) return 1;
        foreach (var (path, content) in files)
            if (!context.Write(path, content)) return 1;
        File.WriteAllText(routes, source.Replace(home, $$"""
            Route.Redirect("/", "/_visit/{{client}}").Name("home");
                    Route.Middleware("auth", "verified").Group(() =>
                    {
                        Route.Get<VisitController>("/_visit/{client}", c => c.Index);
                        Route.Post<VisitController>("/_visit/save", c => c.Save);
                        Route.View("/profile", "profile");
                    });
            """));
        output.WriteLine("Run npm --prefix client ci, npm --prefix client run build, then dotnet run -- migrate.");
        return 0;
    }
}
