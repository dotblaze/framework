using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Html;

namespace DotBlaze.SEO;

public sealed record Metadata(string Site, string Description)
{
    public HtmlString Head(Uri canonical, string? title = null, string? description = null)
    {
        if (canonical.Scheme is not ("http" or "https") || canonical.UserInfo.Length != 0) throw new ArgumentException("Invalid canonical URL.");
        var name = title ?? Site;
        var text = description ?? Description;
        var url = canonical.AbsoluteUri;
        var schema = JsonSerializer.Serialize(new Dictionary<string, string>
            { ["@context"] = "https://schema.org", ["@type"] = "WebPage", ["name"] = name, ["description"] = text, ["url"] = url });
        return new($"""
            <title>{WebUtility.HtmlEncode(name)}</title>
            <meta name="description" content="{WebUtility.HtmlEncode(text)}">
            <link rel="canonical" href="{WebUtility.HtmlEncode(url)}">
            <meta property="og:title" content="{WebUtility.HtmlEncode(name)}">
            <meta property="og:url" content="{WebUtility.HtmlEncode(url)}">
            <script type="application/ld+json">{schema}</script>
            """);
    }
}
