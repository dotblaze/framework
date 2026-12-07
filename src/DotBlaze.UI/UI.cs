using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.UI;

public static class UI
{
    /// <summary>Script and stylesheet tags for the installed UI components, in dependency order.</summary>
    public static IHtmlContent Scripts() => Scripts(esm: false);

    public static IHtmlContent Scripts(bool esm)
    {
        var services = ServiceScope.Current;
        var context = services.GetRequiredService<IHttpContextAccessor>().HttpContext
            ?? throw new InvalidOperationException("UI.Scripts() must be used while rendering an HTTP request.");
        var webRoot = services.GetRequiredService<IWebHostEnvironment>().WebRootFileProvider;
        var versions = services.GetRequiredService<IFileVersionProvider>();
        var pathBase = context.Request.PathBase;
        var html = new HtmlContentBuilder();
        foreach (var path in new[] { "/css/ui.widgets.css", esm ? "/js/ui.esm.js" : "/js/ui.bundle.js" })
        {
            if (!webRoot.GetFileInfo(path).Exists) continue;
            var url = versions.AddFileVersionToPath(pathBase, (pathBase + new PathString(path)).ToUriComponent());
            if (path.EndsWith(".css", StringComparison.Ordinal))
                html.AppendHtml("<link rel=\"stylesheet\" href=\"").Append(url).AppendHtml("\" />");
            else
                html.AppendHtml("<script src=\"").Append(url).AppendHtml(esm ? "\" type=\"module\"></script>" : "\" defer></script>");
        }
        return html;
    }
}
