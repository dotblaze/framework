namespace DotBlaze;

/// <summary>
/// One of the application's guards: who can log in there (a model) and where. A visitor can be logged in with several guards at
/// once, for example as a customer and as an administrator. See <see cref="Auth.Guard"/>.
/// </summary>
public sealed record GuardOptions(string Name, Type UserType, string Home, string LoginPath);

/// <summary>Authentication with a guard other than the current one: <c>Auth.Guard("admin").Attempt(...)</c>.</summary>
public sealed class Guard
{
    readonly AuthManager manager;
    internal Guard(AuthManager manager) => this.manager = manager;

    /// <summary>Check credentials (e.g. new { Email, Password }) and log in if they match.</summary>
    public Task<bool> Attempt(object credentials, bool remember = false) => manager.Attempt(credentials, remember);
    /// <summary>The user matching the credentials (with a correct password), without logging them in; null otherwise.</summary>
    public Task<IAuthenticatable?> Validate(object credentials) => manager.Validate(credentials);
    public Task Login(IAuthenticatable user, bool remember = false) => manager.Login(user, remember);
    /// <summary>Log out of this guard only.</summary>
    public Task Logout() => manager.Logout();
    /// <summary>See <see cref="Auth.LogoutOtherDevices"/>.</summary>
    public Task<bool> LogoutOtherDevices(string password) => manager.LogoutOtherDevices(password);
    public bool Check() => manager.User is not null;
    public bool Guest() => !Check();
    public T? User<T>() where T : class, IAuthenticatable => manager.User as T;
    public object? Id() => manager.User?.GetAuthIdentifier();
}
