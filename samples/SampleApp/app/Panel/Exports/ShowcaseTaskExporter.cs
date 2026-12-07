using DotBlaze.Actions.Exports;
using SampleApp.Panel.Resources.Showcase.Actions;

namespace SampleApp.Panel.Exports;

public sealed class ShowcaseTaskExporter : Exporter<ShowcaseTask>
{
    public override IReadOnlyList<ExportColumn> GetColumns() => [ExportColumn.Make("Title"), ExportColumn.Make("Status"), ExportColumn.Make("Notes")];
}
