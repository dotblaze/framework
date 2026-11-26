using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace DotBlaze;

/// <summary>
/// A user that can log in. Uses the Id and Password properties by default; override if yours are named differently.
/// Only one such type is allowed in the app (or choose one with the auth.model config).
/// </summary>
public interface IAuthenticatable
{
    object GetAuthIdentifier() => GetType().GetProperty("Id")!.GetValue(this)!;
    string GetAuthPassword() => (string)GetType().GetProperty("Password")!.GetValue(this)!;
}

/// <summary>Laravel-style auth on top of ASP.NET Core cookie authentication.</summary>
public static class Auth
{
    static AuthManager Manager => Facade.Resolve<AuthManager>();

    /// <summary>Check credentials (e.g. new { Email, Password }) and log in if they match.</summary>
    public static Task<bool> Attempt(object credentials, bool remember = false) => Manager.Attempt(credentials, remember);
    public static Task Login(IAuthenticatable user, bool remember = false) => Manager.Login(user, remember);
    public static Task Logout() => Manager.Logout();
    public static bool Check() => Manager.User is not null;
    public static bool Guest() => !Check();
    public static T? User<T>() where T : class, IAuthenticatable => Manager.User as T;
    public static object? Id() => Manager.User?.GetAuthIdentifier();
}

public sealed class AuthOptions(AppAssembly app, IConfiguration config)
{
    public Type UserType { get; } = config["auth:model"] is { } name
        ? app.Assembly.GetType(name, throwOnError: true)!
        : app.Types(typeof(IAuthenticatable)).SingleOrDefault() ?? typeof(IAuthenticatable);

    public string Home => config["auth:home"] ?? "/";
    public string LoginPath => config["auth:login"] ?? "/login";

    // Comparison hash used when the user is not found, so response time does not reveal registered emails.
    internal Lazy<string> DummyHash { get; } = new(() => Hash.Make(Guid.NewGuid().ToString()));
}

internal sealed class AuthManager(IHttpContextAccessor accessor, AuthOptions options)
{
    const string UserKey = "dotblaze.auth.user";

    HttpContext Context => accessor.HttpContext ?? throw new InvalidOperationException("Auth can only be used inside an HTTP request.");

    public IAuthenticatable? User => accessor.HttpContext?.Items[UserKey] as IAuthenticatable;

    public async Task<bool> Attempt(object credentials, bool remember)
    {
        var values = Naming.ToDictionary(credentials);
        var passwordKey = values.Keys.FirstOrDefault(k => k.Equals("password", StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException("Credentials must contain a Password.", nameof(credentials));
        var password = values[passwordKey]?.ToString() ?? "";
        values.Remove(passwordKey);

        var user = await FindBy(values);
        if (user is null)
        {
            Hash.Check(password, options.DummyHash.Value);
            return false;
        }
        if (!Hash.Check(password, user.GetAuthPassword())) return false;

        await Login(user, remember);
        return true;
    }

    public async Task Login(IAuthenticatable user, bool remember)
    {
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.GetAuthIdentifier().ToString()!)],
            CookieAuthenticationDefaults.AuthenticationScheme);
        await Context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = remember });
        Context.Items[UserKey] = user;
    }

    public async Task Logout()
    {
        await Context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        Context.Items.Remove(UserKey);
    }

    /// <summary>Middleware: load the user from the cookie once per request.</summary>
    internal async Task LoadUser(HttpContext context)
    {
        var id = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (id is null) return;
        var user = await FindBy(null, id);
        if (user is not null) context.Items[UserKey] = user;
        else await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);   // user has been deleted
    }

    Task<IAuthenticatable?> FindBy(Dictionary<string, object?>? where, object? id = null)
    {
        if (options.UserType == typeof(IAuthenticatable))
            throw new InvalidOperationException("No model implements IAuthenticatable (or set the auth.model config).");
        var method = typeof(AuthManager).GetMethod(nameof(FindTyped), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(options.UserType);
        return (Task<IAuthenticatable?>)method.Invoke(null, [where, id])!;
    }

    static async Task<IAuthenticatable?> FindTyped<T>(Dictionary<string, object?>? where, object? id) where T : Model<T>, IAuthenticatable, new()
    {
        if (id is not null) return await Model<T>.Find(id);

        var p = Expression.Parameter(typeof(T), "u");
        Expression body = Expression.Constant(true);
        foreach (var (key, value) in where!)
        {
            var prop = typeof(T).GetProperties().FirstOrDefault(x => Naming.Normalize(x.Name) == Naming.Normalize(key))
                ?? throw new ArgumentException($"{typeof(T).Name} has no property '{key}'.");
            var holder = Expression.Property(Expression.Constant(new Box(Values.To(value, prop.PropertyType))), nameof(Box.Value));
            body = Expression.AndAlso(body, Expression.Equal(Expression.Property(p, prop), Expression.Convert(holder, prop.PropertyType)));
        }
        return await Model<T>.Where(Expression.Lambda<Func<T, bool>>(body, p)).First();
    }

    sealed record Box(object? Value);
}

/// <summary>Middleware "auth": not logged in → redirect to the login page (or 401 for JSON).</summary>
public sealed class Authenticate(AuthOptions options, ITempDataDictionaryFactory tempData) : IRouteMiddleware
{
    public async Task Handle(HttpContext context, Func<Task> next)
    {
        if (Auth.Check()) { await next(); return; }

        if (context.Request.WantsJson()) { context.Response.StatusCode = StatusCodes.Status401Unauthorized; return; }

        if (HttpMethods.IsGet(context.Request.Method))
        {
            var data = tempData.GetTempData(context);
            data[Flash.Intended] = context.Request.Path + context.Request.QueryString;
            data.Save();
        }
        context.Response.Redirect(options.LoginPath);
    }
}

/// <summary>Middleware "guest": already logged in → redirect to home (auth.home config).</summary>
public sealed class RedirectIfAuthenticated(AuthOptions options) : IRouteMiddleware
{
    public Task Handle(HttpContext context, Func<Task> next)
    {
        if (!Auth.Check()) return next();
        context.Response.Redirect(options.Home);
        return Task.CompletedTask;
    }
}
