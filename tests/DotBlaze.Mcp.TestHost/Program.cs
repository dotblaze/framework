using DotBlaze;
using DotBlaze.Mcp;
using ModelContextProtocol.Server;
using McpRoutes = DotBlaze.Mcp.Mcp;

await Application.Create(args).RunAsync();

public sealed class TestMcpProvider : Provider
{
    public override void Boot(WebApplication app)
    {
        Console.WriteLine("Provider startup diagnostic.");
        McpRoutes.Local<EchoServer>("echo");
        McpRoutes.Web<EchoServer>(app, "/mcp/echo");
    }
}

public sealed class EchoServer : Server
{
    public override Type[] Tools => [typeof(EchoTool)];
}

public sealed class EchoTool
{
    [McpServerTool(Name = "echo")]
    public string Handle(string message)
    {
        Console.WriteLine("Handler diagnostic.");
        return message;
    }
}
