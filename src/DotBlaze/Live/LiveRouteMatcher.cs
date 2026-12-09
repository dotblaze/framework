using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.AspNetCore.Routing.Template;

namespace DotBlaze;

/// <summary>
/// Finds the endpoint the router would pick for a page's path and method, so a Live update can check that the page a
/// component was rendered on still resolves to the same route. Uses each endpoint's route pattern, defaults and
/// constraints, ordered like the router: by <c>Order</c>, then by inbound precedence (literals before parameters).
/// </summary>
internal sealed class LiveRouteMatcher(EndpointDataSource endpoints, ParameterPolicyFactory policies)
{
    sealed record Candidate(RouteEndpoint Endpoint, TemplateMatcher Matcher, (string Name, IRouteConstraint Constraint)[] Constraints, IReadOnlyList<string>? Methods);

    IReadOnlyList<Endpoint>? source;
    Candidate[] candidates = [];

    /// <summary>
    /// A stable identity for a route: the name given with <c>.Name(...)</c>, if any, and its pattern. Generated route
    /// names are left out: they change when routes are added before it.
    /// </summary>
    internal static string Identity(RouteEndpoint endpoint) =>
        endpoint.Metadata.GetMetadata<RouteNameIs>()?.Name + "|/" + (endpoint.RoutePattern.RawText ?? "").Trim('/');

    /// <summary>The endpoint and route values for <paramref name="path"/> requested with <paramref name="method"/>, or null.</summary>
    internal (RouteEndpoint Endpoint, RouteValueDictionary Values)? Match(HttpContext http, string path, string method)
    {
        foreach (var candidate in Candidates())
        {
            if (candidate.Methods is { } methods && !methods.Contains(method, StringComparer.OrdinalIgnoreCase)) continue;
            var values = new RouteValueDictionary();
            if (!candidate.Matcher.TryMatch(path, values)) continue;
            foreach (var (key, value) in candidate.Endpoint.RoutePattern.RequiredValues)
                if (!ReferenceEquals(value, RoutePattern.RequiredValueAny)) values[key] = value;
            if (candidate.Constraints.All(c => c.Constraint.Match(http, null, c.Name, values, RouteDirection.IncomingRequest)))
                return (candidate.Endpoint, values);
        }
        return null;
    }

    Candidate[] Candidates()
    {
        var current = endpoints.Endpoints;
        if (ReferenceEquals(current, source)) return candidates;
        lock (this)
        {
            if (ReferenceEquals(current, source)) return candidates;
            candidates = [.. current.OfType<RouteEndpoint>()
                .Where(e => e.Metadata.GetMetadata<ISuppressMatchingMetadata>()?.SuppressMatching != true)
                .Select(e => (Endpoint: e, Template: new RouteTemplate(e.RoutePattern)))
                .OrderBy(e => e.Endpoint.Order)
                .ThenBy(e => RoutePrecedence.ComputeInbound(e.Template))
                .Select(e => new Candidate(
                    e.Endpoint,
                    new TemplateMatcher(e.Template, new RouteValueDictionary(e.Endpoint.RoutePattern.Defaults)),
                    [.. e.Endpoint.RoutePattern.ParameterPolicies.SelectMany(p => p.Value.Select(reference =>
                        (p.Key, Policy: policies.Create(e.Endpoint.RoutePattern.GetParameter(p.Key), reference))))
                        .Where(p => p.Policy is IRouteConstraint).Select(p => (p.Key, (IRouteConstraint)p.Policy))],
                    e.Endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods is { Count: > 0 } m ? m : null))];
            source = current;
            return candidates;
        }
    }
}
