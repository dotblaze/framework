using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DotBlaze;

/// <summary>
/// Middleware "precognitive": validate a form while the user fills it in, like Laravel's <c>HandlePrecognitiveRequests</c>. A
/// request with the <c>Precognition: true</c> header runs the route's middleware, authorization and form request, but not the
/// action: <c>204</c> if the input is valid, <c>422</c> with the errors otherwise. Laravel's npm clients work with it.
/// </summary>
public sealed class HandlePrecognitiveRequests : IRouteMiddleware
{
    public Task Handle(HttpContext context, Func<Task> next)
    {
        var active = context.Request.Headers["Precognition"].ToString().Equals("true", StringComparison.OrdinalIgnoreCase);
        context.Items[typeof(Precognition)] = new Precognition(active,
            active ? [.. context.Request.Headers.GetCommaSeparatedValues("Precognition-Validate-Only")] : []);
        // When the response starts, because error responses clear the headers.
        context.Response.OnStarting(() =>
        {
            context.Response.Headers.AppendCommaSeparatedValues("Vary", "Precognition");
            if (active) context.Response.Headers["Precognition"] = "true";
            return Task.CompletedTask;
        });
        return next();
    }
}

/// <summary>What the "precognitive" middleware found, for form requests.</summary>
internal sealed partial record Precognition(bool Active, string[] Only)
{
    static readonly object InvalidValues = new();

    /// <summary>Null on routes without the middleware.</summary>
    public static Precognition? Of(HttpContext context) => context.Items[typeof(Precognition)] as Precognition;

    /// <summary>
    /// The errors under the names the client uses, <c>Items[0].Name</c> as <c>items.0.name</c>, and only for the fields it asked about.
    /// </summary>
    public Dictionary<string, string[]> Errors(HttpContext context, IEnumerable<(string Field, string Message)> found)
    {
        var invalid = context.Items[InvalidValues] as Dictionary<string, string> ?? [];
        return found.Select(e => (Field: Name(e.Field), e.Message)).Where(e => !invalid.ContainsKey(e.Field))
            .Concat(invalid.Select(i => (Field: i.Key, Message: i.Value)))
            .Where(e => Only.Length == 0 || Only.Any(only => Matches(only, e.Field)))
            .GroupBy(e => e.Field).ToDictionary(g => g.Key, g => g.Select(e => e.Message).ToArray());
    }

    static bool Matches(string only, string field) =>
        only.Contains('*') ? Regex.IsMatch(field, "^" + Regex.Escape(only).Replace("\\*", "[^.]+") + "$") : Name(only) == field;

    internal static string Name(string property) =>
        string.Join('.', Index().Replace(property, ".$1").Split('.', StringSplitOptions.RemoveEmptyEntries).Select(JsonNamingPolicy.CamelCase.ConvertName));

    [GeneratedRegex(@"\[([^\]]*)\]")]
    private static partial Regex Index();

    /// <summary>
    /// Read a JSON body that may be half filled in: a value that does not fit its property, such as "" for a number, becomes an
    /// error for that field instead of losing the whole input.
    /// </summary>
    public static object? Read(HttpContext context, JsonNode? body, Type type)
    {
        var invalid = new Dictionary<string, string>();
        while (true)
        {
            try
            {
                var model = body.Deserialize(type, JsonSerializerOptions.Web);
                if (invalid.Count > 0) context.Items[InvalidValues] = invalid;
                return model;
            }
            catch (JsonException e) when (e.Path is { Length: > 2 } path && Remove(body, path[2..]))
            {
                var name = Name(path[2..]);
                invalid[name] = $"The {name} field is not valid.";
            }
        }
    }

    static bool Remove(JsonNode? node, string path)
    {
        var keys = path.Contains("['") ? [] : Index().Replace(path, ".$1").Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (keys.Length == 0) return false;
        foreach (var key in keys[..^1]) node = Child(node, key);
        if (node is JsonObject o && Child(o, keys[^1]) is not null) return o.Remove(o.First(p => p.Key.Equals(keys[^1], StringComparison.OrdinalIgnoreCase)).Key);
        if (node is JsonArray a && int.TryParse(keys[^1], out var i) && i < a.Count && a[i] is not null) { a[i] = null; return true; }
        return false;
    }

    static JsonNode? Child(JsonNode? node, string key) => node switch
    {
        JsonObject o => o.FirstOrDefault(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value,
        JsonArray a when int.TryParse(key, out var i) && i < a.Count => a[i],
        _ => null,
    };
}
