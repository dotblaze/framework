using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using DotBlaze.Mcp;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Extensions.Skills;
using ModelContextProtocol.Extensions.Apps;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
#pragma warning disable MCPEXP003, MCPEXP005
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using McpRoutes = DotBlaze.Mcp.Mcp;

namespace DotBlaze.Tests;

public sealed class McpTest
{
    [Fact]
    public async Task Http_server_lists_calls_validates_and_isolates_primitives()
    {
        await using var app = await Start();
        await using var client = Client.Web(Address(app) + "/mcp/test");
        var tools = await client.Tools();
        Assert.Contains(tools, t => t.Name == "echo");
        Assert.DoesNotContain(tools, t => t.Name == "secret");
        Assert.DoesNotContain(tools, t => t.Name == "multiply");
        Assert.Equal(" hello ", ((TextContentBlock)(await client.CallTool("echo", new Dictionary<string, object?> { ["message"] = " hello " })).Content.Single()).Text);
        Assert.True((await client.CallTool("echo", new Dictionary<string, object?> { ["message"] = new string('x', 11) })).IsError);
        await Assert.ThrowsAsync<McpProtocolException>(() => client.CallTool("secret"));
        Assert.Equal("Hi Ada", ((TextContentBlock)(await client.GetPrompt("greeting", new Dictionary<string, object?> { ["name"] = "Ada" })).Messages.Single().Content).Text);
        Assert.Single(await client.ResourceTemplates());
        Assert.Equal("user 42", ((TextResourceContents)(await client.ReadResource("users://42")).Contents.Single()).Text);
        Assert.Single(await client.Resources());
        Assert.Equal("guide", ((TextResourceContents)(await client.ReadResource("docs://guide")).Contents.Single()).Text);
        await using var empty = Client.Web(Address(app) + "/mcp/empty");
        Assert.Empty(await empty.Tools());
        await Assert.ThrowsAsync<McpProtocolException>(() => empty.CallTool("echo", new Dictionary<string, object?> { ["message"] = "no" }));
    }

    [Fact]
    public async Task Catalog_search_and_execute_use_the_same_validation_and_visibility()
    {
        await using var app = await Start();
        await using var client = Client.Web(Address(app) + "/mcp/test");
        var search = await client.CallTool("search_tools", new Dictionary<string, object?> { ["query"] = "multiply" });
        Assert.Contains("multiply", ((TextContentBlock)search.Content.Single()).Text);
        var execute = await client.CallTool("execute_tools", new Dictionary<string, object?>
        {
            ["calls"] = new[] { new { name = "multiply", arguments = new { value = 3 } } },
        });
        Assert.NotEqual(true, execute.IsError);
        Assert.Contains("6", ((TextContentBlock)execute.Content.Single()).Text);
        var invalid = await client.CallTool("execute_tools", new Dictionary<string, object?>
        {
            ["calls"] = new[] { new { name = "multiply", arguments = new { value = -1 } } },
        });
        Assert.True(invalid.IsError);
    }

    [Fact]
    public async Task In_memory_helper_runs_real_protocol_and_scoped_dependencies()
    {
        var services = new ServiceCollection();
        services.AddScoped<EchoService>();
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await using var server = await DotBlaze.Mcp.Testing.TestServer.Create<TestServer>(provider);
        var result = await server.Client.CallToolAsync("echo", new Dictionary<string, object?> { ["message"] = "test" });
        Assert.Equal("test", ((TextContentBlock)result.Content.Single()).Text);
        (await server.Call("echo", new Dictionary<string, object?> { ["message"] = "test" })).AssertSuccessful().AssertText("test");
        (await server.Call("echo")).AssertError();
    }

    public sealed class MemberServer : Server { public override Type[] Tools => [typeof(MemberTool)]; }
    public sealed class MemberTool : IConditionalPrimitive
    {
        public ValueTask<bool> ShouldRegister(ClaimsPrincipal? user, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(user?.Identity?.Name == "editor");
        [McpServerTool(Name = "members")]
        public string Handle() => "allowed";
    }

    [Fact]
    public async Task Acting_as_is_scoped_to_one_protocol_connection()
    {
        await using var provider = new ServiceCollection().BuildServiceProvider();
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "editor")], "test"));
        await using var member = await DotBlaze.Mcp.Testing.TestServer.ActingAs<MemberServer>(provider, principal);
        await using var guest = await DotBlaze.Mcp.Testing.TestServer.Create<MemberServer>(provider);
        Assert.Single(await member.Client.ListToolsAsync());
        (await member.Call("members")).AssertSuccessful().AssertText("allowed");
        Assert.Empty(await guest.Client.ListToolsAsync());
    }

    [Fact]
    public async Task Skills_expose_only_entry_in_listing_and_verify_supporting_files()
    {
        var root = Directory.CreateTempSubdirectory("dotblaze-mcp-skills-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "skills", "guide"));
            File.WriteAllText(Path.Combine(root, "skills", "guide", "SKILL.md"), "---\nname: guide\ndescription: A useful guide\n---\nRead this guide.");
            File.WriteAllText(Path.Combine(root, "skills", "guide", "details.txt"), "details");
            File.WriteAllText(Path.Combine(root, "skills", "guide", ".secret"), "not public");
            var services = new ServiceCollection();
            services.AddSingleton<IHostEnvironment>(new HostingEnvironment { ContentRootPath = root });
            await using var provider = services.BuildServiceProvider();
            await using var server = await DotBlaze.Mcp.Testing.TestServer.Create<SkillsServer>(provider);
            var skills = await server.Client.ListSkillsAsync();
            Assert.Single(skills);
            Assert.Equal("guide", skills[0].Name);
            Assert.Single(await server.Client.ListResourcesAsync());
            var entry = await server.Client.GetSkillAsync(skills[0].Uri);
            Assert.Equal(2, entry.Resources.Entries!.Count);
            var file = await server.Client.ReadSkillResourceAsync(entry, "skill://guide/details.txt");
            Assert.Equal("details", ((TextResourceContents)file.Contents.Single()).Text);
            await Assert.ThrowsAsync<McpProtocolException>(async () => await server.Client.ReadResourceAsync("skill://guide/.secret"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Apps_advertise_capability_and_link_tool_to_html_resource()
    {
        await using var provider = new ServiceCollection().BuildServiceProvider();
        await using var server = await DotBlaze.Mcp.Testing.TestServer.Create<AppsServer>(provider);
        Assert.True(server.Client.ServerCapabilities.Extensions!.ContainsKey(McpApps.ExtensionId));
        var tool = Assert.Single(await server.Client.ListToolsAsync());
        Assert.Contains("ui://test/app.html", tool.ProtocolTool.Meta!.ToJsonString());
        var result = await server.Client.ReadResourceAsync("ui://test/app.html");
        Assert.Equal(McpApps.HtmlMimeType, result.Contents.Single().MimeType);
    }

    public sealed class SkillsServer : Server
    {
        public override DotBlaze.Mcp.Skill[] Skills => [new("skills/guide")];
    }
    public sealed class AppsServer : Server
    {
        public override Type[] Tools => [typeof(AppTool)];
        public override Type[] Resources => [typeof(AppResource)];
    }
    public sealed class AppTool
    {
        [McpServerTool(Name = "show_app"), McpAppUi(ResourceUri = "ui://test/app.html")]
        public string Handle() => "Open the app";
    }
    public sealed class AppResource
    {
        [McpServerResource(UriTemplate = "ui://test/app.html", MimeType = McpApps.HtmlMimeType)]
        public string Handle() => "<!doctype html><html lang=\"en\"><title>Test</title><body>Test</body></html>";
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Http_progress_streams_and_foreign_origins_are_rejected(bool completeResponseFirst)
    {
        await using var app = await Start();
        await using var client = Client.Web(Address(app) + "/mcp/test");
        var sdk = await client.Connect();
        var token = Guid.NewGuid().ToString("N");
        var progress = new TaskCompletionSource<System.Text.Json.Nodes.JsonNode>(TaskCreationOptions.RunContinuationsAsynchronously);
        var responseCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        // The SDK dispatches notifications independently of responses. Keep the registration
        // alive until progress arrives, including when the final tool response completes first.
        await using var registration = sdk.RegisterNotificationHandler(NotificationMethods.ProgressNotification, async (notification, cancellationToken) =>
        {
            if (notification.Params?["progressToken"]?.GetValue<string>() != token) return;
            if (completeResponseFirst) await responseCompleted.Task.WaitAsync(deadline.Token);
            progress.TrySetResult(notification.Params!);
        });
        var result = await sdk.CallToolAsync(new CallToolRequestParams
        {
            Name = "progress",
            Meta = new() { ["progressToken"] = token },
        }, cancellationToken: deadline.Token);
        responseCompleted.TrySetResult();
        Assert.NotEqual(true, result.IsError);
        Assert.Equal("done", ((TextContentBlock)result.Content.Single()).Text);
        var notification = await progress.Task.WaitAsync(deadline.Token);
        Assert.Equal(1, notification["progress"]!.GetValue<double>());
        Assert.Equal(1, notification["total"]!.GetValue<double>());
        Assert.Equal("done", notification["message"]!.GetValue<string>());
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Add("Origin", "https://untrusted.example");
        var response = await http.PostAsync(Address(app) + "/mcp/test", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Stdio_process_keeps_provider_and_handler_diagnostics_off_protocol_stdout()
    {
        var testRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../"));
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var assembly = Path.Combine(testRoot, "DotBlaze.Mcp.TestHost", "bin", configuration, "net10.0", "DotBlaze.Mcp.TestHost.dll");
        Assert.True(File.Exists(assembly), assembly);
        await using var client = Client.Local("dotnet", assembly, "mcp:start", "echo").WithTimeout(TimeSpan.FromSeconds(20));
        Assert.Single(await client.Tools());
        var result = await client.CallTool("echo", new Dictionary<string, object?> { ["message"] = "stdio round trip" });
        Assert.Equal("stdio round trip", ((TextContentBlock)result.Content.Single()).Text);
    }

    [Fact]
    public async Task Output_schema_accepts_valid_and_rejects_invalid_results()
    {
        var services = new ServiceCollection();
        services.AddScoped<EchoService>();
        await using var provider = services.BuildServiceProvider();
        await using var server = await DotBlaze.Mcp.Testing.TestServer.Create<SchemaServer>(provider);
        var valid = await server.Client.CallToolAsync("structured");
        Assert.NotEqual(true, valid.IsError);
        Assert.Equal(3, valid.StructuredContent!.Value.GetProperty("count").GetInt32());
        var invalid = await server.Client.CallToolAsync("invalid_output");
        Assert.True(invalid.IsError);
        Assert.Contains("output schema", ((TextContentBlock)invalid.Content.Single()).Text);
    }

    [Fact]
    public async Task Hidden_resources_and_prompts_cannot_be_read_by_guessing_names()
    {
        await using var provider = new ServiceCollection().BuildServiceProvider();
        await using var server = await DotBlaze.Mcp.Testing.TestServer.Create<HiddenServer>(provider);
        Assert.Empty(await server.Client.ListResourcesAsync());
        Assert.Empty(await server.Client.ListResourceTemplatesAsync());
        Assert.Empty(await server.Client.ListPromptsAsync());
        await Assert.ThrowsAsync<McpProtocolException>(async () => await server.Client.ReadResourceAsync("hidden://fixed"));
        await Assert.ThrowsAsync<McpProtocolException>(async () => await server.Client.ReadResourceAsync("hidden://user/123"));
        await Assert.ThrowsAsync<McpProtocolException>(async () => await server.Client.GetPromptAsync("hidden"));
    }

    public sealed class SchemaServer : Server
    {
        public override Type[] Tools => [typeof(SchemaTool)];
        public override void Configure(McpServerOptions options)
        {
            options.ToolCollection!.Single(t => t.ProtocolTool.Name == "invalid_output").ProtocolTool.OutputSchema =
                System.Text.Json.JsonSerializer.SerializeToElement(new { type = "object", required = new[] { "count" }, properties = new { count = new { type = "integer" } } });
        }
    }
    public sealed class SchemaTool
    {
        [McpServerTool(Name = "structured", UseStructuredContent = true)]
        public CountResult Structured() => new(3);
        [McpServerTool(Name = "invalid_output")]
        public CallToolResult Invalid() => Responses.Structured(new { count = "not an integer" });
        public sealed record CountResult(int Count);
    }
    public sealed class HiddenServer : Server
    {
        public override Type[] Resources => [typeof(HiddenPrimitives)];
        public override Type[] Prompts => [typeof(HiddenPrimitives)];
    }
    public sealed class HiddenPrimitives : IConditionalPrimitive
    {
        public ValueTask<bool> ShouldRegister(ClaimsPrincipal? user, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        [McpServerResource(UriTemplate = "hidden://fixed")]
        public string Fixed() => throw new InvalidOperationException("must not run");
        [McpServerResource(UriTemplate = "hidden://user/{id}")]
        public string Template(string id) => throw new InvalidOperationException("must not run");
        [McpServerPrompt(Name = "hidden")]
        public string Prompt() => throw new InvalidOperationException("must not run");
    }

    [Fact]
    public void Structured_content_requires_an_object_not_an_array_or_scalar()
    {
        Assert.Throws<ArgumentException>(() => Responses.Structured(new[] { 1, 2 }));
        Assert.Throws<ArgumentException>(() => Responses.Structured("scalar"));
        Assert.Equal(System.Text.Json.JsonValueKind.Object, Responses.Structured(new { count = 1 }).StructuredContent!.Value.ValueKind);
    }

    [Fact]
    public async Task Handle_methods_default_to_distinct_class_based_tool_names()
    {
        await using var provider = new ServiceCollection().BuildServiceProvider();
        await using var server = await DotBlaze.Mcp.Testing.TestServer.Create<DefaultNamesServer>(provider);
        var names = (await server.Client.ListToolsAsync()).Select(t => t.Name).ToArray();
        Assert.Contains("first", names);
        Assert.Contains("second", names);
    }
    public sealed class DefaultNamesServer : Server { public override Type[] Tools => [typeof(FirstTool), typeof(SecondTool)]; }
    public sealed class FirstTool { [McpServerTool] public string Handle() => "first"; }
    public sealed class SecondTool { [McpServerTool] public string Handle() => "second"; }

    static async Task<WebApplication> Start()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddScoped<EchoService>();
        new McpServiceProvider().Register(builder.Services, builder.Configuration);
        var app = builder.Build();
        McpRoutes.Web<TestServer>(app, "/mcp/test");
        McpRoutes.Web<EmptyServer>(app, "/mcp/empty");
        await app.StartAsync();
        return app;
    }

    static string Address(WebApplication app) => app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();

    public sealed class EchoService { public string Echo(string message) => message; }
    public sealed class TestServer : Server
    {
        public override Type[] Tools => [typeof(EchoTool), typeof(SecretTool)];
        public override Type[] Resources => [typeof(UserResource)];
        public override Type[] Prompts => [typeof(GreetingPrompt)];
        public override Type[] SearchableTools => [typeof(MultiplyTool)];
    }
    public sealed class EmptyServer : Server;
    public sealed class EchoTool(EchoService service)
    {
        [McpServerTool(Name = "echo"), Description("Echo a short message")]
        public string Handle([MaxLength(10)] string message) => service.Echo(message);

        [McpServerTool(Name = "progress")]
        public async Task<string> Progress(RequestContext<CallToolRequestParams> request, CancellationToken cancellationToken)
        {
            await Responses.Progress(request, new() { Progress = 1, Total = 1, Message = "done" }, cancellationToken);
            return "done";
        }
    }
    public sealed class SecretTool : IConditionalPrimitive
    {
        public ValueTask<bool> ShouldRegister(ClaimsPrincipal? user, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        [McpServerTool(Name = "secret")]
        public string Handle() => throw new InvalidOperationException("must not run");
    }
    public sealed class MultiplyTool
    {
        [McpServerTool(Name = "multiply"), Description("Multiply a nonnegative number by two")]
        public int Handle([Range(0, 100)] int value) => value * 2;
    }
    public sealed class UserResource
    {
        [McpServerResource(Name = "user", UriTemplate = "users://{id}")]
        public string User(string id) => "user " + id;
        [McpServerResource(Name = "guide", UriTemplate = "docs://guide")]
        public string Guide() => "guide";
    }
    public sealed class GreetingPrompt
    {
        [McpServerPrompt(Name = "greeting")]
        public GetPromptResult Handle(string name) => new() { Messages = [Responses.Message("Hi " + name)] };
    }

    [Microsoft.AspNetCore.Authorization.Authorize(Roles = "admin")]
    public sealed class AdminTool
    {
        [McpServerTool(Name = "admin")] public string Admin() => "admin ran";
        [McpServerTool(Name = "open"), Microsoft.AspNetCore.Authorization.AllowAnonymous] public string Open() => "open ran";
    }
    public sealed class AdminCatalogTool
    {
        [McpServerTool(Name = "purge"), Microsoft.AspNetCore.Authorization.Authorize(Roles = "admin")] public string Purge() => "purge ran";
    }
    public sealed class AdminResource
    {
        [McpServerResource(Name = "any", UriTemplate = "files://{name}")] public string Any(string name) => "public " + name;
        [McpServerResource(Name = "secret", UriTemplate = "files://secret"), Microsoft.AspNetCore.Authorization.Authorize(Roles = "admin")]
        public string Secret() => "top secret";
    }
    public sealed class HiddenResource : IConditionalPrimitive
    {
        public ValueTask<bool> ShouldRegister(ClaimsPrincipal? user, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        [McpServerResource(Name = "hidden", UriTemplate = "files://hidden")] public string Hidden() => "hidden";
    }
    public sealed class AdminPrompt
    {
        [McpServerPrompt(Name = "admin-prompt"), Microsoft.AspNetCore.Authorization.Authorize(Roles = "admin")]
        public GetPromptResult Handle() => new() { Messages = [Responses.Message("admin prompt")] };
    }
    public sealed class AdminServer : Server
    {
        public override Type[] Tools => [typeof(AdminTool)];
        public override Type[] Resources => [typeof(AdminResource), typeof(HiddenResource)];
        public override Type[] Prompts => [typeof(AdminPrompt)];
        public override Type[] SearchableTools => [typeof(AdminCatalogTool)];
    }

    static async Task AssertAdminAccess(McpClient client, bool admin)
    {
        static Dictionary<string, object?> Purge() => new() { ["calls"] = new[] { new { name = "purge", arguments = new { } } } };
        static string Text(CallToolResult result) => ((TextContentBlock)result.Content.First()).Text;

        Assert.Equal(admin, (await client.ListToolsAsync()).Any(t => t.Name == "admin"));
        Assert.Contains(await client.ListToolsAsync(), t => t.Name == "open");
        Assert.Equal(admin, (await client.ListPromptsAsync()).Any());
        Assert.Equal(admin, (await client.ListResourcesAsync()).Any(r => r.Uri == "files://secret"));
        Assert.DoesNotContain(await client.ListResourcesAsync(), r => r.Uri == "files://hidden");
        Assert.Equal("open ran", Text(await client.CallToolAsync("open")));
        Assert.Equal("public readme", ((TextResourceContents)(await client.ReadResourceAsync("files://readme")).Contents.Single()).Text);
        // The template registered first also matches this one.
        foreach (var uri in new[] { "files://hidden", "files://HIDDEN", "FILES://hidden", "files://hidden/" })
            Assert.NotEqual("hidden", await Read(uri));
        Assert.Equal(admin, Text(await client.CallToolAsync("search_tools", new Dictionary<string, object?> { ["query"] = "purge" })).Contains("purge"));
        var executed = await client.CallToolAsync("execute_tools", Purge());
        Assert.Equal(admin, executed.IsError != true && Text(executed).Contains("purge ran"));
        if (admin)
        {
            Assert.Equal("admin ran", Text(await client.CallToolAsync("admin")));
            Assert.Equal("top secret", ((TextResourceContents)(await client.ReadResourceAsync("files://secret")).Contents.Single()).Text);
            Assert.Single((await client.GetPromptAsync("admin-prompt")).Messages);
            return;
        }
        await Assert.ThrowsAnyAsync<McpException>(async () => await client.CallToolAsync("admin"));
        foreach (var uri in new[] { "files://secret", "files://SECRET", "FILES://secret", "files://secret/" })
            Assert.NotEqual("top secret", await Read(uri));
        await Assert.ThrowsAnyAsync<McpException>(async () => await client.ReadResourceAsync("files://secret"));
        await Assert.ThrowsAnyAsync<McpException>(async () => await client.GetPromptAsync("admin-prompt"));

        async Task<string?> Read(string uri)
        {
            try { return ((TextResourceContents)(await client.ReadResourceAsync(uri)).Contents.Single()).Text; }
            catch (McpException) { return null; }
        }
    }

    static ClaimsPrincipal Role(string role) => new(new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], "test"));

    [Fact]
    public async Task Authorize_attributes_are_enforced_in_process()
    {
        await using var provider = new ServiceCollection().AddLogging().AddAuthorization().BuildServiceProvider();
        await using var guest = await DotBlaze.Mcp.Testing.TestServer.Create<AdminServer>(provider);
        await AssertAdminAccess(guest.Client, admin: false);
        await using var member = await DotBlaze.Mcp.Testing.TestServer.ActingAs<AdminServer>(provider, Role("member"));
        await AssertAdminAccess(member.Client, admin: false);
        await using var admin = await DotBlaze.Mcp.Testing.TestServer.ActingAs<AdminServer>(provider, Role("admin"));
        await AssertAdminAccess(admin.Client, admin: true);

        // Without the authorization services the attribute cannot be checked: refused, not ignored.
        await using var bare = new ServiceCollection().BuildServiceProvider();
        await using var unchecked_ = await DotBlaze.Mcp.Testing.TestServer.ActingAs<AdminServer>(bare, Role("admin"));
        await Assert.ThrowsAnyAsync<McpException>(async () => await unchecked_.Client.CallToolAsync("admin"));
    }

    [Fact]
    public async Task Authorize_attributes_and_application_filters_are_enforced_over_http()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        new McpServiceProvider().Register(builder.Services, builder.Configuration);
        var filtered = 0;
        builder.Services.AddMcpServer().WithRequestFilters(f => f.AddCallToolFilter(next => (request, token) =>
        {
            Interlocked.Increment(ref filtered);
            return next(request, token);
        }));
        await using var app = builder.Build();
        app.Use((context, next) =>
        {
            if (context.Request.Headers["X-Role"].ToString() is { Length: > 0 } role) context.User = Role(role);
            return next(context);
        });
        McpRoutes.Web<AdminServer>(app, "/mcp/admin");
        await app.StartAsync();

        foreach (var role in new[] { "", "member", "admin" })
        {
            await using var client = await McpClient.CreateAsync(new HttpClientTransport(new()
            {
                Endpoint = new Uri(Address(app) + "/mcp/admin"),
                AdditionalHeaders = new Dictionary<string, string> { ["X-Role"] = role },
            }));
            await AssertAdminAccess(client, admin: role == "admin");
        }
        Assert.True(filtered > 0);
    }
}
