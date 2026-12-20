using System.Text.Json;
using System.Text.RegularExpressions;
using System.Reflection;

[assembly: DotBlaze.DotBlazePackage]
namespace DotBlaze.OpenApi;

[AttributeUsage(AttributeTargets.Method)]
public sealed class ContractAttribute(string response, string? request = null) : Attribute
{
    public string Response => response;
    public string? ValidationError { get; set; }
    public string? Request => request;
}

public sealed class OpenApiCommand : Command
{
    public override string Signature => "openapi:json";
    public override string Description => "Describe explicitly versioned API routes";
    public override Task<int> Handle()
    {
        Line(Generate(Route.Definitions, message => Error(message)));
        return Task.FromResult(0);
    }

    public static string Generate(IEnumerable<RouteDefinition> routes, Action<string> warning)
    {
        var paths = new Dictionary<string, Dictionary<string, object>>();
        static object Content(string schema) => new Dictionary<string, object>
        {
            ["application/json"] = new { schema = JsonSerializer.Deserialize<JsonElement>(schema) }
        };
        foreach (var route in routes.Where(r => r.Version != null))
        {
            var path = Regex.Replace(route.Pattern, @"\{(\w+)(?::[^}]+)?\}", "{$1}");
            var contract = route.Action.GetCustomAttribute<ContractAttribute>();
            if (contract == null) warning($"Missing schema on {route.Identifier ?? path}");
            var auth = route.MiddlewareAliases.Contains("auth");
            var responses = new Dictionary<string, object>
            {
                ["200"] = new { description = "OK", content = Content(contract?.Response ?? "{}") },
                ["422"] = new { description = "Validation failed", content = Content(contract?.ValidationError ??
                    """{"type":"object","properties":{"message":{"type":"string"},"errors":{"type":"object","additionalProperties":{"type":"array","items":{"type":"string"}}}}}""") }
            };
            if (auth)
            {
                var error = Content("""{"type":"object","required":["message"],"properties":{"message":{"type":"string"}}}""");
                responses["401"] = new { description = "Unauthenticated", content = error };
                responses["403"] = new { description = "Forbidden", content = error };
            }
            foreach (var method in route.Methods.Where(m => m != "HEAD"))
            {
                var operation = new Dictionary<string, object>
                {
                    ["operationId"] = route.Identifier ?? route.Action.Name,
                    ["parameters"] = Regex.Matches(path, @"\{(\w+)\}").Select(m => new
                        { name = m.Groups[1].Value, @in = "path", required = true, schema = new { type = "string" } }),
                    ["responses"] = responses, ["deprecated"] = route.Version!.Sunset != null
                };
                if (auth) operation["security"] = new[] { new { bearer = Array.Empty<string>() } };
                var body = contract?.Request;
                if (body == null && method is "POST" or "PUT" or "PATCH" &&
                    route.Action.GetParameters().FirstOrDefault(p => typeof(IFormRequest).IsAssignableFrom(p.ParameterType)) is { } form)
                {
                    try { body = RequestSchema.Infer(form.ParameterType, reason => warning($"{route.Identifier ?? path}: {reason}")); }
                    catch (Exception e) when (e is TargetInvocationException or MissingMethodException)
                    { warning($"{route.Identifier ?? path}: supply a request schema for dynamic validation."); }
                }
                if (body != null) operation["requestBody"] = new { required = true, content = Content(body) };
                if (!paths.ContainsKey(path)) paths[path] = [];
                paths[path].Add(method.ToLowerInvariant(), operation);
            }
        }
        return JsonSerializer.Serialize(new { openapi = "3.0.3", info = new { title = "DotBlaze", version = "1" },
            paths, components = new { securitySchemes = new { bearer = new { type = "http", scheme = "bearer" } } } });
    }
}
