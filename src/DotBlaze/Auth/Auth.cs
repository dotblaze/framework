using System.Security.Claims;
using Microsoft.AspNetCore.DataProtection;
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

    /// <summary>The "remember me" token: the RememberToken property (remember_token column).</summary>
    string? GetRememberToken() => (string?)RememberTokenProperty().GetValue(this);
    void SetRememberToken(string token) => RememberTokenProperty().SetValue(this, token);

    private PropertyInfo RememberTokenProperty() => GetType().GetProperty("RememberToken")
        ?? throw new InvalidOperationException($"{GetType().Name} needs a RememberToken property (t.RememberToken() in the users migration) to use \"remember me\".");
}

/// <summary>Laravel-style authentication backed by the configured session driver.</summary>
public static class Auth
{
    static AuthManager Manager => Facade.Resolve<AuthManager>();

    /// <summary>Check credentials (e.g. new { Email, Password }) and log in if they match.</summary>
    public static Task<bool> Attempt(object credentials, bool remember = false) => Manager.Attempt(credentials, remember);

    /// <summary>The user matching the credentials (with a correct password), without logging them in; null otherwise.</summary>
    public static Task<IAuthenticatable?> Validate(object credentials) => Manager.Validate(credentials);
    public static Task Login(IAuthenticatable user, bool remember = false) => Manager.Login(user, remember);

    /// <summary>Does <paramref name="password"/> match the logged-in user's password?</summary>
    public static bool ValidatePassword(string password) =>
        Manager.User is { } user && Hash.Check(password, user.GetAuthPassword());

    /// <summary>
    /// Record that the user just confirmed their password, so <c>password.confirm</c> routes let them through for
    /// <c>auth.password_timeout</c> seconds (default 3 hours).
    /// </summary>
    public static Task PasswordConfirmed() => Session.Put(RequirePassword.SessionKey, Date.UtcNow.ToUnixTimeSeconds());
    public static Task Logout() => Manager.Logout();
    /// <summary>Run trusted background work as a freshly loaded user, without creating a login session.</summary>
    public static Task RunAs(string identifier, Func<Task> work) => Manager.RunAs(identifier, work);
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
    /// <summary>How long the "remember me" cookie lasts (auth.remember_days, default 400: the most browsers allow).</summary>
    public TimeSpan RememberFor => TimeSpan.FromDays(config.GetValue("auth:remember_days", 400));

    // Comparison hash used when the user is not found, so response time does not reveal registered emails.
    internal Lazy<string> DummyHash { get; } = new(() => Hash.Make(Guid.NewGuid().ToString()));
}

internal sealed class AuthManager(IHttpContextAccessor accessor, AuthOptions options, IDataProtectionProvider protection)
{
    const string UserKey = "dotblaze.auth.user";
    internal const string SessionUserKey = "auth.user_id";
    const string PasswordStampKey = "auth.password_stamp";
    internal static string PasswordStamp(IAuthenticatable user) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes(user.GetAuthPassword())));
    internal const string RememberCookie = ".dotblaze.remember";

    readonly IDataProtector rememberProtector = protection.CreateProtector("DotBlaze.Remember");

    HttpContext Context => accessor.HttpContext ?? throw new InvalidOperationException("Auth can only be used inside an HTTP request.");

    public IAuthenticatable? User => accessor.HttpContext?.Items[UserKey] as IAuthenticatable;

    public async Task<IAuthenticatable?> Validate(object credentials)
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
            return null;
        }
        if (!Hash.Check(password, user.GetAuthPassword())) return null;

        return user;
    }

    public async Task<bool> Attempt(object credentials, bool remember)
    {
        if (await Validate(credentials) is not { } user) return false;
        await Login(user, remember);
        return true;
    }

    public async Task Login(IAuthenticatable user, bool remember)
    {
        await SignIn(user);
        if (remember)
        {
            if (string.IsNullOrEmpty(user.GetRememberToken())) await CycleRememberToken(user);
            Context.Response.Cookies.Append(RememberCookie, rememberProtector.Protect(RememberValue(user)), new CookieOptions
            {
                HttpOnly = true,
                Secure = Context.Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                Expires = Date.UtcNow.Add(options.RememberFor),
                IsEssential = true,
            });
        }
    }

    async Task SignIn(IAuthenticatable user)
    {
        await Session.Regenerate();
        await Session.Put(SessionUserKey, user.GetAuthIdentifier().ToString()!);
        await Session.Put(PasswordStampKey, PasswordStamp(user));
        SetUser(user);
    }

    void SetUser(IAuthenticatable user)
    {
        Context.User = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, user.GetAuthIdentifier().ToString()!),
        ], "Session"));
        Context.Items[UserKey] = user;
    }

    // Evaluate an access policy in the real request before issuing a session or remember cookie.
    internal async Task<bool> Allows(IAuthenticatable candidate, Func<HttpContext, Task<bool>> policy)
    {
        var context = Context;
        var principal = context.User;
        var previous = User;
        try { SetUser(candidate); return await policy(context); }
        finally
        {
            context.User = principal;
            if (previous is null) context.Items.Remove(UserKey);
            else context.Items[UserKey] = previous;
        }
    }

    public async Task RunAs(string identifier, Func<Task> work)
    {
        var previous = accessor.HttpContext;
        var context = new DefaultHttpContext { RequestServices = ServiceScope.Current };
        accessor.HttpContext = context;
        try
        {
            var user = await FindBy(null, identifier) ?? throw new AuthorizationException();
            SetUser(user);
            await work();
        }
        finally { accessor.HttpContext = previous; }
    }

    public async Task Logout()
    {
        // Like Laravel: a new token on logout invalidates "remember me" cookies on every device.
        if (User is { } user && HasRememberToken(user) && !string.IsNullOrEmpty(user.GetRememberToken())) await CycleRememberToken(user);
        Context.User = new ClaimsPrincipal(new ClaimsIdentity());
        Context.Response.Cookies.Delete(RememberCookie);
        Context.Items.Remove(UserKey);
        if (Context.RequestServices.GetService<SessionManager>() is { Exists: true } session) await session.Invalidate();
    }

    /// <summary>Middleware: load the user from the session cookie, or log in again from the "remember me" cookie.</summary>
    internal async Task LoadUser(HttpContext context)
    {
        var id = await Session.Get<string>(SessionUserKey);
        if (id is not null)
        {
            var user = await FindBy(null, id);
            if (user is not null && await Session.Get<string>(PasswordStampKey) is { } stamp && FixedEquals(stamp, PasswordStamp(user)))
                SetUser(user);
            else
            {
                // Old tickets or changed credentials must not remain authenticated (including ASP.NET authorization).
                context.User = new ClaimsPrincipal(new ClaimsIdentity());
                if (context.RequestServices.GetService<SessionManager>() is { Exists: true } session) await session.Invalidate();
            }
            return;
        }

        if (context.Request.Cookies[RememberCookie] is { Length: > 0 } cookie)
        {
            if (await FromRememberCookie(cookie) is { } remembered) { await SignIn(remembered); return; }
            context.Response.Cookies.Delete(RememberCookie);
        }

        // API clients: Authorization: Bearer {token} (models implementing IHasApiTokens).
        if (await ApiTokens.Authenticate(context, options, userId => FindBy(null, userId)) is { } tokenUser) context.Items[UserKey] = tokenUser;
    }

    async Task<IAuthenticatable?> FromRememberCookie(string cookie)
    {
        string value;
        try { value = rememberProtector.Unprotect(cookie); }
        catch (System.Security.Cryptography.CryptographicException) { return null; }

        var parts = value.Split('|');
        if (parts.Length != 3 || await FindBy(null, parts[0]) is not { } user || !HasRememberToken(user)) return null;
        // The password hash is part of the cookie, so changing the password logs out remembered devices.
        return FixedEquals(value, RememberValue(user)) ? user : null;
    }

    string RememberValue(IAuthenticatable user) =>
        $"{user.GetAuthIdentifier()}|{user.GetRememberToken()}|{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(user.GetAuthPassword())))[..16]}";

    static bool FixedEquals(string a, string b) => System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
        System.Text.Encoding.UTF8.GetBytes(a), System.Text.Encoding.UTF8.GetBytes(b));

    static bool HasRememberToken(IAuthenticatable user) => user.GetType().GetProperty("RememberToken") is not null;

    static Task CycleRememberToken(IAuthenticatable user)
    {
        user.SetRememberToken(Str.Random(60));
        return user is IModel model ? model.SaveQuietly() : Task.CompletedTask;
    }

    /// <summary>Find a user by column values (e.g. Email), for password reset and similar flows.</summary>
    internal Task<IAuthenticatable?> FindUser(Dictionary<string, object?> where) => FindBy(where);

    /// <summary>Find a user by id (e.g. the user of a SignalR connection).</summary>
    internal Task<IAuthenticatable?> FindUserById(object id) => FindBy(null, id);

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

/// <summary>
/// Middleware "password.confirm": the user must have confirmed their password within <c>auth.password_timeout</c> seconds
/// (default 10800). Otherwise they are sent to the <c>password.confirm</c> route (or the one given:
/// <c>password.confirm:my.route</c>) and back afterwards; JSON requests get <c>423</c>. Use it after <c>auth</c>.
/// </summary>
public sealed class RequirePassword(IConfiguration config, ITempDataDictionaryFactory tempData) : IParameterizedRouteMiddleware
{
    internal const string SessionKey = "auth.password_confirmed_at";

    public async Task Handle(HttpContext context, Func<Task> next, string[] parameters)
    {
        var confirmedAt = await Session.Get<long>(SessionKey);
        var timeout = config.GetValue("auth:password_timeout", 10800);
        if (confirmedAt > 0 && Date.UtcNow.ToUnixTimeSeconds() - confirmedAt < timeout) { await next(); return; }

        if (context.Request.WantsJson())
        {
            context.Response.StatusCode = StatusCodes.Status423Locked;
            await context.Response.WriteAsJsonAsync(new { message = "Password confirmation required." });
            return;
        }
        if (HttpMethods.IsGet(context.Request.Method))
        {
            var data = tempData.GetTempData(context);
            data[Flash.Intended] = context.Request.Path + context.Request.QueryString;
            data.Save();
        }
        context.Response.Redirect(URL.Route(parameters.FirstOrDefault() ?? "password.confirm", absolute: false));
    }
}

