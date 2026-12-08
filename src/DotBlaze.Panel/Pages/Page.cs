using DotBlaze.Widgets;

namespace DotBlaze.Panel.Pages;

/// <summary>
/// A custom panel page, like Filament's <c>Filament\Pages\Page</c>, routed at <c>/{panel}/{Slug}</c> and listed in the
/// sidebar. Register it with <c>Panel.Pages(typeof(Reports))</c> or <c>Panel.DiscoverPages(...)</c>. Its <see cref="View"/>
/// (a Razor view whose model is the <see cref="PageView"/>) renders below the page header; header and footer widgets
/// render above and below it. Pages are created per request with dependency injection.
/// <code>
/// public sealed class Reports : Page
/// {
///     public override string? NavigationIcon => "heroicon-o-chart-bar";
///     public override string? View => "/Views/Panel/Reports.blade.html";
///     public override IReadOnlyList&lt;Type&gt; GetHeaderWidgets() => [typeof(PostsChart)];
/// }
/// </code>
/// </summary>
public abstract class Page
{
    /// <summary>The page heading and browser title. Defaults to the class name in words ("SalesReport" → "Sales Report").</summary>
    public virtual string Title => Words(GetType().Name);
    public virtual string? Subheading => null;
    /// <summary>The URL after the panel path: lowercase literal segments and {parameter} segments after a literal prefix.
    /// One optional {parameter?} is allowed at the end.
    /// Parameters are available in HttpContext.Request.RouteValues. Parameterized pages are omitted from automatic navigation.
    /// Defaults to the class name in kebab case.</summary>
    public virtual string Slug => string.Join("-", Words(GetType().Name).ToLowerInvariant().Split(' '));
    public virtual string? NavigationIcon => "heroicon-o-document-text";
    public virtual string? ActiveNavigationIcon => null;
    public virtual string? NavigationGroup => null;
    public virtual int NavigationSort => 0;
    public virtual string NavigationLabel => Title;
    public virtual string? NavigationBadgeColor => null;
    public virtual string? NavigationBadgeTooltip => null;
    /// <summary>A count or short text shown next to the navigation label; null for none.</summary>
    public virtual Task<string?> GetNavigationBadge() => Task.FromResult<string?>(null);
    /// <summary>False keeps the page routed but out of the sidebar.</summary>
    public virtual bool ShouldRegisterNavigation => true;
    /// <summary>The Razor view of the page body (model: <see cref="PageView"/>); null renders only the widgets.</summary>
    public virtual string? View => null;
    /// <summary>The maximum width of the page content: sm, md, lg, xl, 2xl … 7xl, full or screen-2xl; null uses the panel's.</summary>
    public virtual string? MaxContentWidth => null;
    /// <summary>Whether the signed-in user may open the page (and see it in the sidebar).</summary>
    public virtual Task<bool> CanAccess() => Task.FromResult(true);
    /// <summary>Loads the page's data before rendering.</summary>
    public virtual Task Mount() => Task.CompletedTask;
    /// <summary>Buttons in the page header. Actions with a URL render as links.</summary>
    public virtual IReadOnlyList<Actions.Action> GetHeaderActions() => [];
    public virtual IReadOnlyList<Type> GetHeaderWidgets() => [];
    public virtual IReadOnlyList<Type> GetFooterWidgets() => [];
    /// <summary>Columns of the header widget grid.</summary>
    public virtual WidgetColumns GetHeaderWidgetsColumns() => 2;
    public virtual WidgetColumns GetFooterWidgetsColumns() => 2;
    /// <summary>Breadcrumbs (URL → label) above the heading; empty for none.</summary>
    public virtual IReadOnlyDictionary<string, string> GetBreadcrumbs() => new Dictionary<string, string>();

    /// <summary>"SalesReport" → "Sales Report".</summary>
    internal static string Words(string name) =>
        System.Text.RegularExpressions.Regex.Replace(name.Split('`')[0], "(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", " ");
}

/// <summary>
/// The panel's home page. Subclass it and register the subclass with <c>Panel.Pages(...)</c> for a custom dashboard
/// (title, widgets, columns, filters …); it then replaces the default one.
/// </summary>
public class Dashboard : Page
{
    public override string Title => "Dashboard";
    public override string Slug => "";
    public override string? NavigationIcon => "heroicon-o-home";
    public override string? ActiveNavigationIcon => "heroicon-s-home";
    public override int NavigationSort => -2;
    /// <summary>The dashboard's widgets. Defaults to the widgets registered with <c>Panel.Widgets(...)</c>.</summary>
    public virtual IReadOnlyList<Type> GetWidgets() => PanelContext.CurrentOrNull?.Panel?.WidgetTypes ?? [];
    /// <summary>Columns of the widget grid (default 2 from the md breakpoint), as Filament's <c>getColumns()</c>.</summary>
    public virtual WidgetColumns GetColumns() => 2;
}

/// <summary>The model of a custom page's view: the page, its panel and the loaded widgets.</summary>
public sealed class PageView
{
    public required Page Page { get; init; }
    public required PanelView Panel { get; init; }
    public IReadOnlyList<Widget> HeaderWidgets { get; init; } = [];
    public IReadOnlyList<Widget> FooterWidgets { get; init; } = [];
    /// <summary>The dashboard's widgets (on a <see cref="Dashboard"/>).</summary>
    public IReadOnlyList<Widget> Widgets { get; init; } = [];
}
