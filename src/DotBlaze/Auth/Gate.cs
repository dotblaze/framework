using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace DotBlaze;

/// <summary>
/// Policy for a model, found automatically in the application assembly (like Laravel's policy discovery).
/// Abilities are public methods: <c>public bool Update(User user, Post post)</c>; "view-any" / "viewAny" → ViewAny.
/// The first parameter is the user; make it nullable (<c>User?</c>) to let guests through.
/// Methods may return bool or Task&lt;bool&gt;; the constructor may take services from DI.
/// An optional <c>Before(User user, string ability)</c> returning bool? runs first (null = continue).
/// </summary>
public abstract class Policy<TModel>;

/// <summary>Thrown by <see cref="Gate.Authorize"/>; becomes a 403 response.</summary>
public sealed class AuthorizationException(string message = "This action is unauthorized.") : Exception(message);

/// <summary>Laravel-style authorization: abilities defined with closures, and policies per model.</summary>
public static class Gate
{
    static GateRegistry Registry => Facade.Resolve<GateRegistry>();

    /// <summary>Define an ability. Guests are denied without calling the callback.</summary>
    public static void Define<TUser>(string ability, Func<TUser, bool> callback) where TUser : class, IAuthenticatable =>
        Registry.Define(ability, (user, _) => Task.FromResult(user is TUser u && callback(u)));

    public static void Define<TUser>(string ability, Func<TUser, Task<bool>> callback) where TUser : class, IAuthenticatable =>
        Registry.Define(ability, async (user, _) => user is TUser u && await callback(u));

    public static void Define<TUser, TArg>(string ability, Func<TUser, TArg, bool> callback) where TUser : class, IAuthenticatable =>
        Registry.Define(ability, (user, args) => Task.FromResult(user is TUser u && args is [TArg a, ..] && callback(u, a)));

    public static void Define<TUser, TArg>(string ability, Func<TUser, TArg, Task<bool>> callback) where TUser : class, IAuthenticatable =>
        Registry.Define(ability, async (user, args) => user is TUser u && args is [TArg a, ..] && await callback(u, a));

    /// <summary>Runs before every check; return true/false to decide, null to continue (e.g. admins can do anything).</summary>
    public static void Before(Func<IAuthenticatable?, string, bool?> callback) => Registry.AddBefore(callback);

    /// <summary>Register a policy explicitly (policies in the application assembly are found automatically).</summary>
    public static void Policy<TModel, TPolicy>() where TPolicy : Policy<TModel> => Registry.Policies[typeof(TModel)] = typeof(TPolicy);

    public static Task<bool> Allows(string ability, params object?[] arguments) => ForUser(CurrentUser()).Allows(ability, arguments);
    public static async Task<bool> Denies(string ability, params object?[] arguments) => !await Allows(ability, arguments);
    /// <summary>Throws <see cref="AuthorizationException"/> (403) unless allowed.</summary>
    public static Task Authorize(string ability, params object?[] arguments) => ForUser(CurrentUser()).Authorize(ability, arguments);

    /// <summary>Check abilities for another user (null = guest).</summary>
    public static UserGate ForUser(IAuthenticatable? user) => new(Registry, user);

    static IAuthenticatable? CurrentUser() => ServiceScope.Current.GetService<AuthManager>()?.User;
}

public sealed class UserGate
{
    readonly GateRegistry registry;
    readonly IAuthenticatable? user;

    internal UserGate(GateRegistry registry, IAuthenticatable? user)
    {
        this.registry = registry;
        this.user = user;
    }

    public Task<bool> Allows(string ability, params object?[] arguments) => registry.Check(user, ability, arguments);
    public async Task<bool> Denies(string ability, params object?[] arguments) => !await Allows(ability, arguments);

    public async Task Authorize(string ability, params object?[] arguments)
    {
        if (!await Allows(ability, arguments)) throw new AuthorizationException();
    }
}

/// <summary>Abilities and policies. Singleton; abilities are usually defined in a provider's Boot.</summary>
internal sealed class GateRegistry
{
    readonly ConcurrentDictionary<string, Func<IAuthenticatable?, object?[], Task<bool>>> abilities = new(StringComparer.OrdinalIgnoreCase);
    ImmutableList<Func<IAuthenticatable?, string, bool?>> befores = [];
    static readonly NullabilityInfoContext Nullability = new();

    internal ConcurrentDictionary<Type, Type> Policies { get; }

    public GateRegistry(AppAssembly app)
    {
        Policies = new(app.Types(typeof(Policy<>)).ToDictionary(PolicyModel, t => t));
    }

    internal void Define(string ability, Func<IAuthenticatable?, object?[], Task<bool>> callback) => abilities[ability] = callback;
    internal void AddBefore(Func<IAuthenticatable?, string, bool?> callback) => ImmutableInterlocked.Update(ref befores, b => b.Add(callback));

    internal async Task<bool> Check(IAuthenticatable? user, string ability, object?[] arguments)
    {
        var allowed = await Evaluate(user, ability, arguments);
        Instrumentation.Emit(() => new GateEvaluated(ability, allowed, user, arguments));
        return allowed;
    }

    async Task<bool> Evaluate(IAuthenticatable? user, string ability, object?[] arguments)
    {
        foreach (var before in befores)
            if (before(user, ability) is { } decided) return decided;

        // A model instance or a model type (for abilities like "create") as first argument → its policy.
        var modelType = arguments is [Type t, ..] ? t : arguments is [{ } first, ..] ? first.GetType() : null;
        if (modelType is not null && PolicyFor(modelType) is { } policyType)
            return await CallPolicy(policyType, user, ability, arguments is [Type, .. var rest] ? rest : arguments);

        if (abilities.TryGetValue(ability, out var callback)) return await callback(user, arguments);
        return false;
    }

    Type? PolicyFor(Type model)
    {
        for (var t = model; t is not null && t != typeof(object); t = t.BaseType)
            if (Policies.TryGetValue(t, out var policy)) return policy;
        return null;
    }

    static async Task<bool> CallPolicy(Type policyType, IAuthenticatable? user, string ability, object?[] arguments)
    {
        var policy = ActivatorUtilities.CreateInstance(ServiceScope.Current, policyType);
        var methods = policyType.GetMethods(BindingFlags.Public | BindingFlags.Instance);

        var before = methods.FirstOrDefault(m => m.Name == "Before" && m.GetParameters().Length == 2);
        if (before is not null && Allowed(before.GetParameters()[0], user) && await Invoke(before, policy, [user, ability]) is bool decided)
            return decided;

        var name = Naming.Normalize(ability.Replace("-", ""));
        var method = methods.FirstOrDefault(m => Naming.Normalize(m.Name) == name && m.GetParameters().Length == arguments.Length + 1);
        if (method is null || !Allowed(method.GetParameters()[0], user)) return false;
        return await Invoke(method, policy, [user, .. arguments]) is true;
    }

    // A guest reaches a policy method only when its user parameter is nullable (User? user).
    static bool Allowed(ParameterInfo userParameter, IAuthenticatable? user) => user is not null
        ? userParameter.ParameterType.IsInstanceOfType(user)
        : Nullability.Create(userParameter).ReadState == NullabilityState.Nullable;

    static async Task<object?> Invoke(MethodInfo method, object target, object?[] arguments)
    {
        var result = method.Invoke(target, arguments);
        return result switch
        {
            Task<bool> b => await b,
            Task<bool?> b => await b,
            _ => result,
        };
    }

    static Type PolicyModel(Type policy)
    {
        for (var b = policy.BaseType; b is not null; b = b.BaseType)
            if (b.IsGenericType && b.GetGenericTypeDefinition() == typeof(Policy<>)) return b.GetGenericArguments()[0];
        throw new InvalidOperationException($"{policy.Name} is not a Policy<T>.");
    }
}

/// <summary>Route authorization from <c>.Can("update", "post")</c>: runs after model binding, before the action.</summary>
internal sealed record CanMetadata(string Ability, string[] Parameters, Type? ModelType);

/// <summary>A route's <c>.Can(...)</c> check that passed, with its arguments (kept so live components can check it again).</summary>
internal sealed record PassedCan(string Ability, object?[] Arguments)
{
    public const string ItemsKey = "dotblaze.can.passed";
}

internal sealed class GateFilter : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        foreach (var can in context.HttpContext.GetEndpoint()?.Metadata.GetOrderedMetadata<CanMetadata>() ?? [])
        {
            var args = new List<object?>();
            if (can.ModelType is not null) args.Add(can.ModelType);
            foreach (var parameter in can.Parameters)
            {
                var key = context.ActionArguments.Keys.FirstOrDefault(k => k.Equals(parameter, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException($"Can(\"{can.Ability}\"): the action has no '{parameter}' parameter.");
                args.Add(context.ActionArguments[key]);
            }
            if (!await Gate.Allows(can.Ability, [.. args]))
            {
                context.Result = new ContentResult { StatusCode = StatusCodes.Status403Forbidden, Content = "403 | This action is unauthorized.", ContentType = "text/plain" };
                return;
            }
            if (context.HttpContext.Items[PassedCan.ItemsKey] is not List<PassedCan> passed)
                context.HttpContext.Items[PassedCan.ItemsKey] = passed = [];
            passed.Add(new(can.Ability, [.. args]));
        }
        await next();
    }
}
