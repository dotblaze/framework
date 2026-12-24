using DotBlaze;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Models;

namespace SampleApp.Tests;

[Collection("app")]
public class WayfinderTest(BlogApp app) : IClassFixture<BlogApp>
{
    static RouteDefinition Named(string pattern, string? name, string method = "GET", string action = "Index")
    {
        var route = new RouteDefinition
        {
            Methods = [method], Pattern = pattern, NamePrefix = "",
            Controller = typeof(Controllers.PostController), Action = typeof(Controllers.PostController).GetMethod(action)!,
        };
        return name is null ? route : route.Name(name);
    }

    static Dictionary<string, string> Files(params RouteDefinition[] routes) => Wayfinder.Files(routes, typeof(Post).Assembly, true, true);

    [Fact]
    public async Task The_command_writes_changed_files_and_removes_only_its_own()
    {
        var folder = Directory.CreateTempSubdirectory("wayfinder").FullName;
        try
        {
            async Task<(int Code, string Out)> Generate(string options = "")
            {
                var output = new StringWriter();
                var code = await app.Run(() => Commands.Call(ServiceScope.Current, ["wayfinder:generate", "--path=" + folder, .. options.Split(' ', StringSplitOptions.RemoveEmptyEntries)], output, output, default));
                return (code, output.ToString());
            }
            Assert.Equal(0, (await Generate()).Code);
            var posts = Path.Combine(folder, "routes/posts/index.ts");
            Assert.Contains("export const show = route<[args: { 'post': Model<'id'> } | [Model<'id'>] | Model<'id'>], 'get' | 'head'>(['get', 'head'], '/posts/{post}', [{ name: 'post', key: 'id' }]);", File.ReadAllText(posts));
            Assert.Contains("import { route, type Model } from '../../wayfinder';", File.ReadAllText(posts));
            Assert.Contains("['put', 'patch'], '/posts/{post}'", File.ReadAllText(Path.Combine(folder, "actions/SampleApp/Controllers/PostController.ts")));
            Assert.Contains("(0 changed)", (await Generate()).Out);

            Directory.CreateDirectory(Path.Combine(folder, "routes/gone"));
            File.WriteAllText(Path.Combine(folder, "routes/gone/index.ts"), Wayfinder.Header + "old");
            File.WriteAllText(Path.Combine(folder, "routes/mine.ts"), "export {};");
            await Generate();
            Assert.False(File.Exists(Path.Combine(folder, "routes/gone/index.ts")));
            Assert.True(File.Exists(Path.Combine(folder, "routes/mine.ts")));

            File.WriteAllText(posts, "mine");
            Assert.Equal(1, (await Generate()).Code);
            Assert.Equal("mine", File.ReadAllText(posts));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Parameters_keep_their_names_and_become_optional_or_catch_all()
    {
        var file = Files(Named("/{lang=en}/{year:int}/{slug:regex(^[a-z]{{2}}$)}/{**rest}", "a.archive"), Named("/find/{term?}", "a.find"))["routes/a/index.ts"];
        Assert.Contains("'/{lang}/{year}/{slug}/{rest}', [{ name: 'lang', optional: true }, { name: 'year' }, { name: 'slug' }, { name: 'rest', all: true }]", file);
        Assert.Contains("[args?: { 'term'?: Value } | [Value?] | Value]", file);
        Assert.Contains("import { route, type Value } from", file);
    }

    [Fact]
    public void Names_become_valid_identifiers_and_clashes_are_reported()
    {
        Assert.Equal(["twoFactor", "deleteRoute", "_2fa", "index"], new[] { "two-factor", "delete", "2fa", "Index" }.Select(Wayfinder.Identifier));
        Assert.Throws<InvalidOperationException>(() => Files(Named("/a", "x.a-b"), Named("/b", "x.aB")));
        // One action at two addresses.
        var file = Files(Named("/a", null), Named("/b", null))["actions/SampleApp/Controllers/PostController.ts"];
        Assert.Contains("export const index = {\n    '/a': route<[], 'get'>(['get'], '/a', []),\n    '/b': ", file);
    }
}
