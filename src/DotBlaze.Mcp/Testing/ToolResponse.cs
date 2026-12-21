using ModelContextProtocol.Protocol;

namespace DotBlaze.Mcp.Testing;

public sealed class ToolResponse(CallToolResult result)
{
    public CallToolResult Result { get; } = result;

    public ToolResponse AssertSuccessful() => Result.IsError == true
        ? throw new InvalidOperationException("Expected a successful MCP tool result.") : this;

    public ToolResponse AssertError() => Result.IsError != true
        ? throw new InvalidOperationException("Expected an MCP tool error.") : this;

    public ToolResponse AssertText(string expected) =>
        Result.Content.OfType<TextContentBlock>().Any(block => block.Text == expected)
            ? this : throw new InvalidOperationException($"Missing MCP text block '{expected}'.");
}
