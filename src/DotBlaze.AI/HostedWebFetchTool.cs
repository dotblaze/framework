using Microsoft.Extensions.AI;

namespace DotBlaze.ArtificialIntelligence;

/// <summary>Provider-managed URL retrieval. Supported by Anthropic and Gemini; never fetches URLs in the application.</summary>
/// <remarks>Anthropic accepts provider options such as allowed_domains, max_uses, citations, and max_content_tokens.
/// Gemini URL context accepts no options. Restrict domains when processing sensitive data alongside untrusted input.</remarks>
public sealed class HostedWebFetchTool(IReadOnlyDictionary<string, object?>? additionalProperties = null) : AITool
{
    public override string Name => "web_fetch";
    public override string Description => "Retrieve content from URLs using the provider's hosted fetch tool.";
    public override IReadOnlyDictionary<string, object?> AdditionalProperties { get; } = additionalProperties ?? new Dictionary<string, object?>();
}
