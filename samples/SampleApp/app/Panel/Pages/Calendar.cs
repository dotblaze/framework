using DotBlaze.Actions;
using DotBlaze.Panel.Pages;
using SampleApp.Panel.Widgets;

namespace SampleApp.Panel.Pages;

public sealed class Calendar : Page
{
    public override string? NavigationGroup => "Showcase";
    public override string? NavigationIcon => "heroicon-o-calendar-days";
    public override string? MaxContentWidth => "full";
    public override IReadOnlyList<Type> GetHeaderWidgets() => [typeof(AppointmentsCalendar)];
    public override IReadOnlyList<DotBlaze.Actions.Action> GetHeaderActions() => [
        DotBlaze.Actions.Action.Make("appointments").Label("Manage appointments").Url("/admin/appointments"),
        DotBlaze.Actions.Action.Make("create").Label("New appointment").Url("/admin/appointments/create")
    ];
}
