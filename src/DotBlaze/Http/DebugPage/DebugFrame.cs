using System.Diagnostics;
using System.Text;
using static DotBlaze.DeveloperExceptionPage;

namespace DotBlaze;

internal sealed record DebugFrame(string Method, string File, int Line, bool Application, string? SourcePath)
{
    public string Location => Line > 0 ? $"{File}:{Line}" : File;

    public static DebugFrame From(StackFrame frame, IHostEnvironment environment)
    {
        var method = frame.GetMethod();
        var type = method?.DeclaringType;
        var name = method?.Name ?? "(unknown method)";
        var end = type?.Name.LastIndexOf('>') ?? -1;
        if (name == "MoveNext" && type?.Name.StartsWith('<') == true && end > 1)
        {
            name = type.Name[1..end];
            type = type.DeclaringType;
        }
        var methodName = type is null ? name : $"{type.FullName}.{name}";
        var assembly = method?.Module.Assembly.GetName().Name;
        var file = frame.GetFileName();
        var relative = file is null ? null : Path.GetRelativePath(environment.ContentRootPath, file).Replace('\\', '/');
        var local = relative is not null && !relative.StartsWith("../", StringComparison.Ordinal) && !Path.IsPathRooted(relative);
        var application = assembly == environment.ApplicationName || local;
        return new(methodName, local ? relative! : Path.GetFileName(file) ?? assembly ?? name,
            frame.GetFileLineNumber(), application, local ? relative : null);
    }

    public string Excerpt(IHostEnvironment environment)
    {
        const string unavailable = """<p class="empty-source">Source is unavailable for this frame.</p>""";
        if (SourcePath is null || Line <= 0) return unavailable;
        try
        {
            var file = environment.ContentRootFileProvider.GetFileInfo(SourcePath);
            if (!file.Exists || file.IsDirectory) return unavailable;
            using var reader = new StreamReader(file.CreateReadStream());
            var lines = new StringBuilder();
            var first = Math.Max(1, Line - 5);
            var lastRead = 0;
            while (lastRead < (long)Line + 5 && reader.ReadLine() is { } source)
            {
                lastRead++;
                if (lastRead < first) continue;
                lines.Append($"""<div class="code-line{(lastRead == Line ? " fault" : "")}"><span class="line-number">{lastRead}</span><code>{H(source)}</code></div>""");
            }
            return lastRead < Line ? unavailable : $"""<div class="code-scroll" tabindex="0" aria-label="Source code"><div class="code-lines">{lines}</div></div>""";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return unavailable;
        }
    }
}
