using DotBlaze.Actions.Exports;
using SampleApp.Models;

namespace SampleApp.Panel.Exports;

public sealed class PostExporter : Exporter<Post>
{
    public override IReadOnlyList<ExportColumn> GetColumns() => [ExportColumn.Make("Title"), ExportColumn.Make("Body"), ExportColumn.Make("CreatedAt").Label("Created")];
}
