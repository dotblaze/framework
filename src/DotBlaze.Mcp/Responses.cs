using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace DotBlaze.Mcp;

/// <summary>Response factories that retain the SDK's protocol types and metadata.</summary>
public static class Responses
{
    /// <summary>Await delivery before returning the final result; omitted when the client supplies no progress token.</summary>
    public static async Task Progress(RequestContext<CallToolRequestParams> request, ProgressNotificationValue value, CancellationToken cancellationToken = default)
    {
        if (request.Params.ProgressToken is { } token)
            await request.Server.NotifyProgressAsync(token, value, cancellationToken: cancellationToken);
    }

    public static CallToolResult Text(string text) => new() { Content = [new TextContentBlock { Text = text }] };
    public static CallToolResult Error(string text) => new() { IsError = true, Content = [new TextContentBlock { Text = text }] };
    public static CallToolResult Structured<T>(T value)
    {
        var content = JsonSerializer.SerializeToElement(value);
        if (content.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("MCP structured content must be a JSON object.", nameof(value));
        return new() { StructuredContent = content, Content = [new TextContentBlock { Text = content.GetRawText() }] };
    }
    public static ImageContentBlock Image(byte[] bytes, string mimeType) => new() { Data = bytes, MimeType = mimeType };
    public static AudioContentBlock Audio(byte[] bytes, string mimeType) => new() { Data = bytes, MimeType = mimeType };
    public static TextResourceContents Resource(string uri, string text, string mimeType = "text/plain") => new() { Uri = uri, Text = text, MimeType = mimeType };
    public static BlobResourceContents Blob(string uri, byte[] bytes, string mimeType) => new() { Uri = uri, Blob = bytes, MimeType = mimeType };
    public static PromptMessage Message(string text, Role role = Role.User) => new() { Role = role, Content = new TextContentBlock { Text = text } };
}
