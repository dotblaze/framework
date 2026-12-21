namespace DotBlaze.Mcp;

internal sealed class MakeServerCommand : GeneratorCommand
{
    public override string Signature => "make:mcp-server {name} {--f|force}";
    public override string Description => "Create an MCP server definition";
    public override Task<int> Handle() => Generate("app/Mcp/Servers", "Mcp.Servers", (ns, name) => $$"""
        using DotBlaze.Mcp;

        namespace {{ns}};

        public sealed class {{name}} : Server
        {
            public override string Name => "{{name}}";
            public override string Version => "1.0.0";
            public override string Instructions => "Describe how clients should use this server.";
            public override Type[] Tools => [];
            public override Type[] Resources => [];
            public override Type[] Prompts => [];
        }
        """);
}

internal sealed class MakeToolCommand : GeneratorCommand
{
    public override string Signature => "make:mcp-tool {name} {--f|force}";
    public override string Description => "Create an MCP tool";
    public override Task<int> Handle() => Generate("app/Mcp/Tools", "Mcp.Tools", (ns, name) => $$"""
        using System.ComponentModel;
        using System.ComponentModel.DataAnnotations;
        using ModelContextProtocol.Server;

        namespace {{ns}};

        public sealed class {{name}}
        {
            [McpServerTool, Description("Describe what this tool does.")]
            public string Handle([Description("The input to process."), MaxLength(1000)] string input) => input;
        }
        """);
}

internal sealed class MakeResourceCommand : GeneratorCommand
{
    public override string Signature => "make:mcp-resource {name} {--f|force}";
    public override string Description => "Create an MCP resource";
    public override Task<int> Handle() => Generate("app/Mcp/Resources", "Mcp.Resources", (ns, name) => $$"""
        using System.ComponentModel;
        using ModelContextProtocol.Server;

        namespace {{ns}};

        public sealed class {{name}}
        {
            [McpServerResource(UriTemplate = "app://resources/{{name}}", MimeType = "text/plain"), Description("Describe this resource.")]
            public string Handle() => "Resource content.";
        }
        """);
}

internal sealed class MakePromptCommand : GeneratorCommand
{
    public override string Signature => "make:mcp-prompt {name} {--f|force}";
    public override string Description => "Create an MCP prompt";
    public override Task<int> Handle() => Generate("app/Mcp/Prompts", "Mcp.Prompts", (ns, name) => $$"""
        using System.ComponentModel;
        using DotBlaze.Mcp;
        using ModelContextProtocol.Protocol;
        using ModelContextProtocol.Server;

        namespace {{ns}};

        public sealed class {{name}}
        {
            [McpServerPrompt, Description("Describe this prompt.")]
            public GetPromptResult Handle([Description("The subject to discuss.")] string subject) =>
                new() { Messages = [Responses.Message($"Explain {subject}.")] };
        }
        """);
}

internal sealed class MakeAppCommand : GeneratorCommand
{
    public override string Signature => "make:mcp-app {name} {--f|force}";
    public override string Description => "Create a linked MCP tool and self-contained HTML app resource";
    public override Task<int> Handle() => Generate("app/Mcp/Apps", "Mcp.Apps", (ns, name) => $$"""
        using System.ComponentModel;
        using ModelContextProtocol.Extensions.Apps;
        using ModelContextProtocol.Server;

        namespace {{ns}};

        // Register this class in both Server.Tools and Server.Resources.
        #pragma warning disable MCPEXP003
        public sealed class {{name}}
        {
            const string AppUri = "ui://{{name.ToLowerInvariant()}}/app.html";

            [McpServerTool(Name = "show_{{name.ToLowerInvariant()}}"), McpAppUi(ResourceUri = AppUri)]
            [Description("Open the {{name}} app.")]
            public string Show() => "Open {{name}}";

            [McpServerResource(UriTemplate = AppUri, MimeType = McpApps.HtmlMimeType)]
            [Description("The {{name}} dashboard.")]
            public string Dashboard() => "<!doctype html><html lang=\"en\"><title>{{name}}</title><body><main><h1>{{name}}</h1></main></body></html>";
        }
        #pragma warning restore MCPEXP003
        """);
}

internal sealed class MakeAppResourceCommand : GeneratorCommand
{
    public override string Signature => "make:mcp-app-resource {name} {--f|force}";
    public override string Description => "Create an MCP HTML app resource";
    public override Task<int> Handle() => Generate("app/Mcp/Resources", "Mcp.Resources", (ns, name) => $$"""
        using System.ComponentModel;
        using ModelContextProtocol.Server;

        namespace {{ns}};

        public sealed class {{name}}
        {
            [McpServerResource(UriTemplate = "ui://{{name}}/app.html", MimeType = "text/html;profile=mcp-app")]
            [Description("An interactive MCP app.")]
            public string Handle() => "<!doctype html><html lang=\"en\"><title>{{name}}</title><body><main><h1>{{name}}</h1></main></body></html>";
        }
        """);
}

internal sealed class MakeSkillCommand : GeneratorCommand
{
    public override string Signature => "make:mcp-skill {name} {--f|force}";
    public override string Description => "Create an MCP skill definition";
    public override Task<int> Handle() => Generate("app/Mcp/Skills", "Mcp.Skills", (ns, name) => $$"""
        using DotBlaze.Mcp;

        namespace {{ns}};

        // Author resources/skills/{{name}}/SKILL.md with name and description frontmatter before registering.
        public sealed class {{name}}() : Skill("resources/skills/{{name}}");
        """);
}
