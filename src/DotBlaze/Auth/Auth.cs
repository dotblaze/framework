using System.Security.Claims;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace DotBlaze;

/// <summary>
/// A user that can log in. Uses the Id and Password properties by default; override if yours are named differently.
/// With several such types in the app, name the default one in the auth.model config and give the others a guard.
/// </summary>
public interface IAuthenticatable
{
    object GetAuthIdentifier() => GetType().GetProperty("Id")!.GetValue(this)!;
    string GetAuthPassword() => (string)GetType().GetProperty("Password")!.GetValue(this)!;
    /// <summary>Set the password's hash, for <see cref="Auth.LogoutOtherDevices"/>.</summary>
    void SetAuthPassword(string hash) => GetType().GetProperty("Password")!.SetValue(this, hash);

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

    /// <summary>
    /// Authenticate with a guard from <c>auth.guards</c>: <c>Auth.Guard("admin").User&lt;Admin>()</c>. The other methods of
    /// this class use the current guard: the one the <c>auth:admin</c> middleware chose, otherwise the default.
    /// </summary>
    public static Guard Guard(string name) => new(Manager.For(name));

    /// <summary>Make a guard the current one for the rest of this request.</summary>
    public static void ShouldUse(string guard) => Manager.Use(guard);

    /// <summary>
    /// Log the user out everywhere but here: other browsers and remembered devices. Needs the current password, which is hashed
    /// again; logins made with the old hash end. False if the password is wrong. API tokens stay valid.
    /// </summary>
    public static Task<bool> LogoutOtherDevices(string password) => Manager.LogoutOtherDevices(password);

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
    public static Task PasswordConfirmed() => Session.Put(Manager.Key(RequirePassword.SessionKey), Date.UtcNow.ToUnixTimeSeconds());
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
    /// <summary>The name of the default guard (auth.guard, default "web").</summary>
    public string DefaultGuard { get; } = config["auth:guard"] is { Length: > 0 } guard ? guard : "web";

    /// <summary>The user model of the default guard.</summary>
    public Type UserType => Guard(DefaultGuard).UserType;

    readonly Lazy<Dictionary<string, GuardOptions>> guards = new(() =>
    {
        var standard = config["auth:guard"] is { Length: > 0 } named ? named : "web";
        var found = new Dictionary<string, GuardOptions>(StringComparer.Ordinal);
        foreach (var section in config.GetSection("auth:guards").GetChildren().Where(s => s.Key != standard))
            found[section.Key] = new(section.Key, Model(app, section["model"] ?? throw new InvalidOperationException($"The guard '{section.Key}' needs a model in config/Auth.cs: model = \"App.Models.Admin\".")),
                section["home"] ?? config["auth:home"] ?? "/", section["login"] ?? config["auth:login"] ?? "/login");

        // Without a configured model: the only one that no other guard uses.
        var own = config.GetSection($"auth:guards:{standard}");
        var model = own["model"] ?? config["auth:model"];
        found[standard] = new(standard, model is not null ? Model(app, model)
                : (app.Types(typeof(IAuthenticatable)).ToList() is { Count: > 1 } all ? all.FindAll(t => found.Values.All(g => g.UserType != t)) : app.Types(typeof(IAuthenticatable)).ToList()) switch
                {
                    [] => typeof(IAuthenticatable),
                    [var only] => only,
                    var several => throw new InvalidOperationException($"Several models can log in ({string.Join(", ", several.Select(t => t.Name))}). Name the default one in config/Auth.cs with model = \"...\", and give the others a guard."),
                },
            own["home"] ?? config["auth:home"] ?? "/", own["login"] ?? config["auth:login"] ?? "/login");
        return found;
    });

    static Type Model(AppAssembly app, string name) => app.Assembly.GetType(name) ?? app.Types(typeof(IAuthenticatable)).FirstOrDefault(t => t.FullName == name)
        ?? throw new InvalidOperationException($"The model '{name}' in config/Auth.cs does not exist.");

    internal IReadOnlyCollection<GuardOptions> Guards => guards.Value.Values;

    public GuardOptions Guard(string name) => guards.Value.GetValueOrDefault(name)
        ?? throw new InvalidOperationException($"The guard '{name}' is not defined in config/Auth.cs (auth.guards).");

    public string Home => Guard(DefaultGuard).Home;
    public string LoginPath => Guard(DefaultGuard).LoginPath;
    /// <summary>How long the "remember me" cookie lasts (auth.remember_days, default 400: the most browsers allow).</summary>
    public TimeSpan RememberFor => TimeSpan.FromDays(config.GetValue("auth:remember_days", 400));

    // Comparison hash used when the user is not found, so response time does not reveal registered emails.
    internal Lazy<string> DummyHash { get; } = new(() => Hash.Make(Guid.NewGuid().ToString()));
}

internal sealed class AuthManager(IHttpContextAccessor accessor, AuthOptions options, IDataProtectionProvider protection)
{
    // Null: whichever guard is current, see Use.
    string? fixedGuard;
    const string GuardKey = "dotblaze.auth.guard";

    public string GuardName => fixedGuard ?? accessor.HttpContext?.Items[GuardKey] as string ?? options.DefaultGuard;
    public GuardOptions Guard => options.Guard(GuardName);

    public AuthManager For(string guard) => new(accessor, options, protection) { fixedGuard = options.Guard(guard).Name };

    /// <summary>Make a guard current: its user is the user of the request.</summary>
    public void Use(string guard) => Context.Items[GuardKey] = options.Guard(guard).Name;

    /// <summary>The name of a session value or cookie for this guard. The default guard's names have no suffix.</summary>
    public string Key(string name) => GuardName == options.DefaultGuard ? name : $"{name}.{GuardName}";

    /// <summary>Is anyone logged in with the session, with any guard?</summary>
    public bool AnySessionUser => accessor.HttpContext is { } context && ApiTokens.Current is null && options.Guards.Any(g => context.Items[Item(g.Name)] is not null);

    const string UserKey = "dotblaze.auth.user";
    internal const string SessionUserKey = "auth.user_id";
    const string PasswordStampKey = "auth.password_stamp";
    internal static string PasswordStamp(IAuthenticatable user) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes(user.GetAuthPassword())));
    internal const string RememberCookie = ".dotblaze.remember";

    readonly IDataProtector rememberProtector = protection.CreateProtector("DotBlaze.Remember");

    HttpContext Context => accessor.HttpContext ?? throw new InvalidOperationException("Auth can only be used inside an HTTP request.");

    static string Item(string guard) => $"{UserKey}.{guard}";
    public IAuthenticatable? User => accessor.HttpContext?.Items[Item(GuardName)] as IAuthenticatable;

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
        if (Guard.UserType != typeof(IAuthenticatable) && !Guard.UserType.IsInstanceOfType(user))
            throw new InvalidOperationException($"The guard '{GuardName}' logs in {Guard.UserType.Name} models, not {user.GetType().Name}. Use Auth.Guard(...) with that model's guard.");
        await SignIn(user);
        if (remember) await Remember(user);
    }

    async Task Remember(IAuthenticatable user)
    {
        if (string.IsNullOrEmpty(user.GetRememberToken())) await CycleRememberToken(user);
        Context.Response.Cookies.Append(Key(RememberCookie), rememberProtector.Protect(RememberValue(user)), new CookieOptions
        {
            HttpOnly = true,
            Secure = Context.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Expires = Date.UtcNow.Add(options.RememberFor),
            IsEssential = true,
        });
    }

    public async Task<bool> LogoutOtherDevices(string password)
    {
        if (User is not { } user || ApiTokens.Current is not null || !Hash.Check(password, user.GetAuthPassword())) return false;
        if (user is not IModel model) throw new InvalidOperationException($"{user.GetType().Name} is not a model.");
        user.SetAuthPassword(Hash.Make(password));
        await model.SaveQuietly();
        await Session.Put(Key(PasswordStampKey), PasswordStamp(user));
        if (Context.Request.Cookies.ContainsKey(Key(RememberCookie))) await Remember(user);
        return true;
    }

    async Task SignIn(IAuthenticatable user)
    {
        await Session.Regenerate();
        await Session.Put(Key(SessionUserKey), user.GetAuthIdentifier().ToString()!);
        await Session.Put(Key(PasswordStampKey), PasswordStamp(user));
        SetUser(user);
    }

    void SetUser(IAuthenticatable user)
    {
        Context.Items[Item(GuardName)] = user;
        // ASP.NET Core's principal is always the default guard's user: an id alone does not say whose it is, and CSRF tokens
        // are bound to it before a route's middleware chooses a guard.
        if (GuardName == options.DefaultGuard) Context.User = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, user.GetAuthIdentifier().ToString()!),
        ], "Session"));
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
            if (previous is null) context.Items.Remove(Item(GuardName));
            else context.Items[Item(GuardName)] = previous;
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
        Context.Response.Cookies.Delete(Key(RememberCookie));
        await End(Context);
    }

    /// <summary>End this guard's login: the whole session, or only its part when another guard is logged in too.</summary>
    async Task End(HttpContext context)
    {
        context.Items.Remove(Item(GuardName));
        if (GuardName == options.DefaultGuard) context.User = new ClaimsPrincipal(new ClaimsIdentity());
        if (context.RequestServices.GetService<SessionManager>() is not { Exists: true } session) return;
        var others = false;
        foreach (var guard in options.Guards)
            if (guard.Name != GuardName && await Session.Get<string>(For(guard.Name).Key(SessionUserKey)) is not null) others = true;
        if (!others) { await session.Invalidate(); return; }
        await Session.Forget(Key(SessionUserKey), Key(PasswordStampKey), Key(RequirePassword.SessionKey));
        await Session.Regenerate();
    }

    /// <summary>Middleware: load the user from the session cookie, or log in again from the "remember me" cookie.</summary>
    internal async Task LoadUser(HttpContext context)
    {
        var session = false;
        foreach (var guard in options.Guards) session |= await For(guard.Name).LoadSessionUser(context);
        if (session) return;

        // API clients: Authorization: Bearer {token} (models implementing IHasApiTokens).
        foreach (var guard in options.Guards)
        {
            var manager = For(guard.Name);
            if (await ApiTokens.Authenticate(context, guard.UserType, id => manager.FindBy(null, id)) is not { } user) continue;
            context.Items[Item(guard.Name)] = user;
            return;
        }
    }

    /// <summary>True if the session or the cookie named a user, even one that is no longer valid.</summary>
    async Task<bool> LoadSessionUser(HttpContext context)
    {
        var id = await Session.Get<string>(Key(SessionUserKey));
        if (id is not null)
        {
            var user = await FindBy(null, id);
            if (user is not null && await Session.Get<string>(Key(PasswordStampKey)) is { } stamp && FixedEquals(stamp, PasswordStamp(user)))
                SetUser(user);
            else await End(context);   // old tickets or changed credentials must not remain authenticated
            return true;
        }

        if (context.Request.Cookies[Key(RememberCookie)] is { Length: > 0 } cookie)
        {
            if (await FromRememberCookie(cookie) is { } remembered) { await SignIn(remembered); return true; }
            context.Response.Cookies.Delete(Key(RememberCookie));
        }
        return false;
    }

    async Task<IAuthenticatable?> FromRememberCookie(string cookie)
    {
        string value;
        try { value = rememberProtector.Unprotect(cookie); }
        catch (System.Security.Cryptography.CryptographicException) { return null; }

        var parts = value.Split('|');
        if (parts.Length < 3 || await FindBy(null, parts[0]) is not { } user || !HasRememberToken(user)) return null;
        // The password hash is part of the cookie, so changing the password logs out remembered devices.
        return FixedEquals(value, RememberValue(user)) ? user : null;
    }

    string RememberValue(IAuthenticatable user) =>
        $"{user.GetAuthIdentifier()}|{user.GetRememberToken()}|{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(user.GetAuthPassword())))[..16]}" +
        // A cookie of one guard is not valid for another.
        (GuardName == options.DefaultGuard ? "" : $"|{GuardName}");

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
        if (Guard.UserType == typeof(IAuthenticatable))
            throw new InvalidOperationException("No model implements IAuthenticatable (or set the auth.model config).");
        var method = typeof(AuthManager).GetMethod(nameof(FindTyped), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(Guard.UserType);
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

/// <summary>
/// Middleware "auth": not logged in → redirect to the login page (or 401 for JSON). With guards (<c>auth:admin,web</c>), the
/// first one with a user becomes the current guard; without a user, the first one's login page is used.
/// </summary>
public sealed class Authenticate(AuthOptions options, ITempDataDictionaryFactory tempData) : IParameterizedRouteMiddleware
{
    public async Task Handle(HttpContext context, Func<Task> next, string[] parameters)
    {
        foreach (var guard in parameters)
            if (Auth.Guard(guard).Check()) { Auth.ShouldUse(guard); await next(); return; }
        if (parameters.Length == 0 && Auth.Check()) { await next(); return; }

        if (context.Request.WantsJson()) { context.Response.StatusCode = StatusCodes.Status401Unauthorized; return; }

        if (HttpMethods.IsGet(context.Request.Method))
        {
            var data = tempData.GetTempData(context);
            data[Flash.Intended] = context.Request.Path + context.Request.QueryString;
            data.Save();
        }
        context.Response.Redirect(options.Guard(parameters.FirstOrDefault() ?? options.DefaultGuard).LoginPath);
    }
}

/// <summary>
/// Middleware "guest": already logged in → redirect to home (auth.home config). With a guard (<c>guest:admin</c>), only a login
/// with that guard counts, and it becomes the current guard, so the page logs in there.
/// </summary>
public sealed class RedirectIfAuthenticated(AuthOptions options) : IParameterizedRouteMiddleware
{
    public Task Handle(HttpContext context, Func<Task> next, string[] parameters)
    {
        var user = parameters.Length == 0 ? (Auth.Check() ? options.DefaultGuard : null) : parameters.FirstOrDefault(g => Auth.Guard(g).Check());
        if (user is not null)
        {
            context.Response.Redirect(options.Guard(user).Home);
            return Task.CompletedTask;
        }
        if (parameters.Length > 0) Auth.ShouldUse(parameters[0]);
        return next();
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
        var confirmedAt = await Session.Get<long>(context.RequestServices.GetRequiredService<AuthManager>().Key(SessionKey));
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

