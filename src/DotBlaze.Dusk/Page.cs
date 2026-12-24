namespace DotBlaze.Dusk;

/// <summary>A page of your application: its address, a check that the browser is there, and names for its elements.</summary>
public abstract class Page
{
    public abstract string Url { get; }
    /// <summary>Runs after <c>Visit(page)</c> and <c>On(page)</c>. By default the path must match.</summary>
    public virtual Browser Assert(Browser browser) => browser.AssertPathIs(Url.Split('?')[0]);
    /// <summary>Short names for selectors: <c>["@email"] = "input[name=email]"</c>.</summary>
    public virtual Dictionary<string, string> Elements => [];
}

/// <summary>A part that several pages share, such as a date picker. Used with <c>browser.Within(new DatePicker(), b => ...)</c>.</summary>
public abstract class Component
{
    /// <summary>The root element of the component.</summary>
    public abstract string Selector { get; }
    public virtual Browser Assert(Browser browser) => browser;
    public virtual Dictionary<string, string> Elements => [];
}
