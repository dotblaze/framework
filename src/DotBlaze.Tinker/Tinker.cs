using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.Scripting;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.Tinker;

/// <summary>The result of one evaluation: what to print, and whether it failed.</summary>
public sealed record TinkerResult(bool Success, string Output);

/// <summary>
/// A C# scripting session with the application loaded, like Laravel's Tinker (PsySH). Variables and <c>using</c> directives
/// carry over between evaluations; <c>await</c> works at the top level. Facades and models work because the code runs in
/// the caller's service scope.
/// </summary>
public sealed class TinkerSession(AppAssembly app)
{
    static readonly CSharpParseOptions ScriptParse = CSharpParseOptions.Default.WithKind(SourceCodeKind.Script).WithLanguageVersion(LanguageVersion.Latest);
    static readonly JsonSerializerOptions Json = new(ModelJson.Options) { WriteIndented = true };

    ScriptState<object?>? state;
    ScriptOptions? options;

    /// <summary>The namespaces imported in every session: the usual System ones, DotBlaze, and every namespace of the app and its packages.</summary>
    public IReadOnlyList<string> Imports => [.. Options().Imports];

    /// <summary>Is <paramref name="code"/> a whole statement or expression (or does it need more lines, e.g. an open brace)?</summary>
    public static bool IsComplete(string code) =>
        SyntaxFactory.IsCompleteSubmission(SyntaxFactory.ParseSyntaxTree(code, ScriptParse));

    public async Task<TinkerResult> Evaluate(string code, CancellationToken cancellation = default)
    {
        try
        {
            state = state is null
                ? await CSharpScript.RunAsync<object?>(code, Options(), cancellationToken: cancellation)
                : await state.ContinueWithAsync<object?>(code, Options(), cancellation);
            if (state.Exception is { } thrown) return new(false, Describe(thrown));
            // A statement (`var x = 1;`) has no value to print; an expression (`x + 1`, no semicolon) does, even when it is null.
            var last = SyntaxFactory.ParseSyntaxTree(code, ScriptParse).GetCompilationUnitRoot().Members.LastOrDefault();
            var isExpression = last is Microsoft.CodeAnalysis.CSharp.Syntax.GlobalStatementSyntax
            {
                Statement: Microsoft.CodeAnalysis.CSharp.Syntax.ExpressionStatementSyntax { SemicolonToken.IsMissing: true },
            };
            return new(true, isExpression ? Format(state.ReturnValue) : "");
        }
        catch (CompilationErrorException e)
        {
            return new(false, string.Join(Environment.NewLine, e.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString())));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return new(false, Describe(e));
        }
    }

    /// <summary>How a value is shown: strings quoted, numbers and dates as text, models and collections as JSON.</summary>
    public static string Format(object? value)
    {
        switch (value)
        {
            case null: return "null";
            case string s: return JsonSerializer.Serialize(s);
            case bool b: return b ? "true" : "false";
            case IFormattable f when value.GetType().IsPrimitive || value is decimal or DateTime or DateTimeOffset or DateOnly or TimeOnly or TimeSpan or Guid:
                return f.ToString(null, CultureInfo.CurrentCulture);
            case Enum e: return $"{e.GetType().Name}.{e}";
            case Type t: return t.FullName ?? t.Name;
            case Delegate d: return d.Method.ToString() ?? d.ToString()!;
        }
        try { return JsonSerializer.Serialize(value, value.GetType(), Json); }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException or JsonException)
        {
            return value is IEnumerable items && value is not IDictionary
                ? "[" + string.Join(", ", items.Cast<object?>().Select(Format)) + "]"
                : value.ToString() ?? value.GetType().Name;
        }
    }

    static string Describe(Exception e)
    {
        while (e is TargetInvocationException or AggregateException { InnerExceptions.Count: 1 } && e.InnerException is { } inner) e = inner;
        return $"{e.GetType().Name}: {e.Message}";
    }

    ScriptOptions Options() => options ??= ScriptOptions.Default
        .WithLanguageVersion(LanguageVersion.Latest)
        .WithReferences(References())
        .WithImports(Namespaces())
        .WithAllowUnsafe(false)
        .WithOptimizationLevel(OptimizationLevel.Debug);

    // Every assembly the app can load (the trusted platform list: the framework, the app, and its NuGet packages).
    IEnumerable<MetadataReference> References()
    {
        var paths = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies().Concat(app.Assemblies))
            if (!assembly.IsDynamic && assembly.Location.Length > 0) paths.Add(assembly.Location);
        return paths.Where(File.Exists).Select(p => (MetadataReference)MetadataReference.CreateFromFile(p));
    }

    IEnumerable<string> Namespaces()
    {
        string[] common = ["System", "System.Linq", "System.Collections.Generic", "System.Threading.Tasks", "System.Text", "DotBlaze"];
        var own = app.Assemblies
            .SelectMany(a => { try { return a.GetExportedTypes(); } catch (ReflectionTypeLoadException e) { return e.Types.OfType<Type>(); } })
            .Select(t => t.Namespace)
            .Where(ns => ns is { Length: > 0 } && !ns.StartsWith("Microsoft.", StringComparison.Ordinal) && !ns.StartsWith("System", StringComparison.Ordinal))
            .Select(ns => ns!)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);
        return common.Concat(own).Distinct(StringComparer.Ordinal);
    }
}

/// <summary>
/// <c>dotblaze tinker</c>: an interactive C# console with the application loaded. <c>--execute="code"</c> runs one piece of code
/// and exits; piped input (<c>echo 'await User.Count()' | dotblaze tinker</c>) runs line by line.
/// </summary>
public sealed class TinkerCommand(AppAssembly app) : Command
{
    public override string Signature => "tinker {--execute= : Run this code and exit}";
    public override string Description => "Interact with your application in a C# console";

    public override async Task<int> Handle()
    {
        var session = new TinkerSession(app);
        if (Option("execute") is { Length: > 0 } code)
        {
            var result = await session.Evaluate(code, Stopping);
            Write(result);
            return result.Success ? 0 : 1;
        }

        var interactive = !System.Console.IsInputRedirected;
        if (interactive) Info($"DotBlaze Tinker (C# {LanguageVersionFacts.ToDisplayString(LanguageVersion.Latest.MapSpecifiedToEffectiveVersion())}). Type 'exit' to quit, 'help' for help.");
        var failed = false;
        var buffer = new System.Text.StringBuilder();
        while (!Stopping.IsCancellationRequested)
        {
            if (interactive) Out.Write(buffer.Length == 0 ? "> " : "* ");
            var line = System.Console.In.ReadLine();
            if (line is null) break;
            if (buffer.Length == 0)
            {
                var command = line.Trim();
                if (command is "exit" or "quit" or "exit;" or "quit;") break;
                if (command.Length == 0) continue;
                if (command is "help") { Help(); continue; }
            }
            buffer.AppendLine(line);
            var text = buffer.ToString();
            if (!TinkerSession.IsComplete(text)) continue;
            buffer.Clear();
            var result = await session.Evaluate(text, Stopping);
            failed |= !result.Success;
            Write(result);
        }
        return interactive || !failed ? 0 : 1;
    }

    void Write(TinkerResult result)
    {
        if (result.Output.Length == 0) return;
        if (result.Success) Line("= " + result.Output.Replace("\n", "\n  "));
        else Error(result.Output);
    }

    void Help()
    {
        Line("Type C# code: an expression prints its value, statements and declarations carry over.");
        Line("  await Post.Query().Count()");
        Line("  var user = await User.Find(1); user.Name");
        Line("Unfinished code continues on the next line (shown as *). 'exit' quits.");
    }
}
