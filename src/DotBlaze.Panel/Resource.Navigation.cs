namespace DotBlaze.Panel;

/// <summary>The sidebar navigation properties of a resource, as in Filament.</summary>
public abstract partial class Resource
{
    /// <summary>The sidebar icon (a Heroicons/Lucide name such as "heroicon-o-document-text").</summary>
    public virtual string? NavigationIcon => "heroicon-o-rectangle-stack";
    /// <summary>The icon while the resource is open; defaults to the solid variant of an outline Heroicon.</summary>
    public virtual string? ActiveNavigationIcon => null;
    /// <summary>The sidebar label; defaults to <see cref="Label"/>.</summary>
    public virtual string NavigationLabel => Label;
    /// <summary>A count or short text after the sidebar label (for example the number of records), or null.</summary>
    public virtual Task<string?> GetNavigationBadge() => Task.FromResult<string?>(null);
    /// <summary>The badge's panel color (primary by default).</summary>
    public virtual string? NavigationBadgeColor => null;
    public virtual string? NavigationBadgeTooltip => null;
    /// <summary>False keeps the resource routed but out of the sidebar.</summary>
    public virtual bool ShouldRegisterNavigation => true;
}
