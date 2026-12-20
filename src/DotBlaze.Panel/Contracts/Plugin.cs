namespace DotBlaze.Panel.Contracts;

public interface IPlugin
{
    string GetId();
    void Register(Panel panel);
    Task Boot(PanelContext context) => Task.CompletedTask;
}

/// <summary>Additional content for an authorized record detail page.</summary>
public interface IRecordSection : IPlugin
{
    string View { get; }
    Task<object?> Load(PanelView page);
}

public interface IHasTenants
{
    Task<IEnumerable<object>> GetTenants(PanelOptions panel);
    Task<bool> CanAccessTenant(object tenant);
}
