namespace DotBlaze.Widgets;

/// <summary>Filament's account widget: the signed-in user's avatar, "Welcome", their name and a sign-out button.</summary>
public class AccountWidget : Widget
{
    public override int Sort => -3;
}

/// <summary>The panel's info widget (Filament's FilamentInfoWidget): the brand, the panel package and its version.</summary>
public class PanelInfoWidget : Widget
{
    public override int Sort => -2;
    /// <summary>An optional documentation link shown in the widget.</summary>
    public virtual string? DocumentationUrl => null;
}
