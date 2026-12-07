namespace DotBlaze.Schemas.Components;

/// <summary>
/// Tabs that switch on the client (ARIA tabs, arrow keys). Every tab's fields stay in the form, so saving
/// validates all of them; tabs with errors are marked.
/// </summary>
public sealed class Tabs : LayoutComponent<Tabs>
{
    public int ActiveTabIndex { get; private set; }
    public string? QueryStringKey { get; private set; }
    public bool IsVertical { get; private set; }
    public bool IsContained { get; private set; } = true;
    public IReadOnlyList<Tab> TabList => ChildComponents.OfType<Tab>().ToArray();
    public static Tabs Make(string? label = null) => new() { LabelText = label ?? "" };
    public static Tabs Make(string label, params Tab[] tabs) => new Tabs { LabelText = label }.Schema(tabs);
    /// <summary>The tab open at first, counted from 1 like Filament's activeTab().</summary>
    public Tabs ActiveTab(int tab) { ArgumentOutOfRangeException.ThrowIfLessThan(tab, 1); ActiveTabIndex = tab - 1; return this; }
    /// <summary>Keeps the open tab in the URL (?tab=...) so reloading or sharing the link opens it again.</summary>
    public Tabs PersistTabInQueryString(string key = "tab")
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(key, "^[a-zA-Z][a-zA-Z0-9_-]*$")) throw new ArgumentException("Use a simple query string key.", nameof(key));
        QueryStringKey = key; return this;
    }
    /// <summary>Tab buttons in a column on the left.</summary>
    public Tabs Vertical(bool vertical = true) { IsVertical = vertical; return this; }
    /// <summary>Without the card around the tabs (Filament's contained(false)).</summary>
    public Tabs Contained(bool contained = true) { IsContained = contained; return this; }
}

/// <summary>One tab of <see cref="Tabs"/>.</summary>
public sealed class Tab : LayoutComponent<Tab>
{
    public string? IconName { get; private set; }
    public string? BadgeText { get; private set; }
    public string BadgeColorName { get; private set; } = "primary";
    public static Tab Make(string label) => new() { LabelText = label };
    public Tab Label(string label) { LabelText = label; return this; }
    public Tab Icon(string icon) { IconName = icon; return this; }
    public Tab Badge(object badge, string? color = null) { BadgeText = Support.PropertyPath.Format(badge); if (color is not null) BadgeColorName = SchemaGuard.Color(color); return this; }
    public Tab BadgeColor(string color) { BadgeColorName = SchemaGuard.Color(color); return this; }
    /// <summary>The value used in the query string when the Tabs persist the open tab.</summary>
    public string Slug => Identifier("tab")[4..];
}

/// <summary>
/// A multi-step form with a numbered header. In panel forms "Next" validates the current step's fields on the server
/// before moving on; the last step shows the submit button.
/// </summary>
public sealed class Wizard : LayoutComponent<Wizard>
{
    public int StartStepIndex { get; private set; }
    public bool IsSkippable { get; private set; }
    public string? SubmitLabel { get; private set; }
    public string NextLabel { get; private set; } = "Next";
    public string PreviousLabel { get; private set; } = "Back";
    public IReadOnlyList<Step> StepList => ChildComponents.OfType<Step>().ToArray();
    public static Wizard Make(params Step[] steps) => new Wizard().Steps(steps);
    public Wizard Steps(params Step[] steps) { ChildComponents = steps.ToArray(); return this; }
    /// <summary>The step shown first, counted from 1.</summary>
    public Wizard StartOnStep(int step) { ArgumentOutOfRangeException.ThrowIfLessThan(step, 1); StartStepIndex = step - 1; return this; }
    /// <summary>Lets the user jump to any step from the header without validating the steps before it.</summary>
    public Wizard Skippable(bool skippable = true) { IsSkippable = skippable; return this; }
    /// <summary>Shows a submit button on the last step (and hides the form's own buttons).</summary>
    public Wizard SubmitAction(string label = "Submit") { SubmitLabel = label; return this; }
    public Wizard NextActionLabel(string label) { NextLabel = label; return this; }
    public Wizard PreviousActionLabel(string label) { PreviousLabel = label; return this; }
    /// <summary>The identifier the panel uses for this wizard (its Key or a slug of the step labels).</summary>
    public string WizardId => Identifier("wizard");
}

/// <summary>One step of a <see cref="Wizard"/>.</summary>
public sealed class Step : LayoutComponent<Step>
{
    public string? DescriptionText { get; private set; }
    public string? IconName { get; private set; }
    public static Step Make(string label) => new() { LabelText = label };
    public Step Label(string label) { LabelText = label; return this; }
    public Step Description(string description) { DescriptionText = description; return this; }
    public Step Icon(string icon) { IconName = icon; return this; }
}
