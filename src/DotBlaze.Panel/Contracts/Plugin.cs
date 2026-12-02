namespace DotBlaze.Panel.Contracts;

public interface IPlugin
{
    string GetId();
    void Register(Panel panel);
    Task Boot(PanelContext context) => Task.CompletedTask;
}

public interface IHasTenants
{
    Task<IEnumerable<object>> GetTenants(PanelOptions panel);
    Task<bool> CanAccessTenant(object tenant);
}
