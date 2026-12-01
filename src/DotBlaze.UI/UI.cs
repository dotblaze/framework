using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.UI;

public static class UI
{
    /// <summary>Script and stylesheet tags for the installed UI components, in dependency order.</summary>
    public static IHtmlContent Scripts()
    {
        var services = ServiceScope.Current;
        var context = services.GetRequiredService<IHttpContextAccessor>().HttpContext
            ?? throw new InvalidOperationException("UI.Scripts() must be used while rendering an HTTP request.");
        var webRoot = services.GetRequiredService<IWebHostEnvironment>().WebRootFileProvider;
        var versions = services.GetRequiredService<IFileVersionProvider>();
        var pathBase = context.Request.PathBase;
        var html = new HtmlContentBuilder();
        foreach (var path in UiProvider.AssetPaths)
        {
            if (!webRoot.GetFileInfo(path).Exists) continue;
            var url = versions.AddFileVersionToPath(pathBase, (pathBase + new PathString(path)).ToUriComponent());
            if (path.EndsWith(".css", StringComparison.Ordinal))
                html.AppendHtml("<link rel=\"stylesheet\" href=\"").Append(url).AppendHtml("\" />");
            else
                html.AppendHtml("<script src=\"").Append(url).AppendHtml("\" defer></script>");
        }
        return html;
    }
}
