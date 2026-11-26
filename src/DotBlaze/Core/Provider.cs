namespace DotBlaze;

/// <summary>
/// Laravel-style service provider. Subclasses in the application assembly are discovered automatically.
/// (It is not named ServiceProvider to avoid clashing with Microsoft.Extensions.DependencyInjection.ServiceProvider.)
/// </summary>
public abstract class Provider
{
    public virtual void Register(IServiceCollection services, IConfiguration config) { }
    public virtual void Boot(WebApplication app) { }
}
