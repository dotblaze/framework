namespace DotBlaze.Actions;

public sealed class ImportAction : Action
{
    public Type? ImporterType { get; private set; }
    public bool IsQueued { get; private set; }
    public string QueueName { get; private set; } = "default";
    public string? QueueConnection { get; private set; }
    public ImportAction Queued(string queue = "default", string? connection = null) { IsQueued = true; QueueName = queue; QueueConnection = connection; return this; }
    public int MaximumRows { get; private set; } = 1000;
    public static ImportAction Make() => BuiltIn<ImportAction>("import", "Import", "import", true, "heroicon-m-arrow-up-tray", "gray");
    public ImportAction Importer<TImporter>() { ImporterType = typeof(TImporter); return this; }
    public ImportAction MaxRows(int rows) { ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1); ArgumentOutOfRangeException.ThrowIfGreaterThan(rows, 10000); MaximumRows = rows; return this; }
}

public sealed class ExportAction : Action
{
    public Type? ExporterType { get; private set; }
    public bool IsQueued { get; private set; }
    public string QueueName { get; private set; } = "default";
    public string? QueueConnection { get; private set; }
    public ExportAction Queued(string queue = "default", string? connection = null) { IsQueued = true; QueueName = queue; QueueConnection = connection; return this; }
    public int MaximumRows { get; private set; } = 1000;
    public static ExportAction Make() => BuiltIn<ExportAction>("export", "Export", "export", true, "heroicon-m-arrow-down-tray", "gray");
    public ExportAction Exporter<TExporter>() { ExporterType = typeof(TExporter); return this; }
    public ExportAction MaxRows(int rows) { ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1); ArgumentOutOfRangeException.ThrowIfGreaterThan(rows, 10000); MaximumRows = rows; return this; }
}

/// <summary>Exports the selected table records (CSV or XLSX) with an exporter.</summary>
public sealed class ExportBulkAction : Action
{
    public Type? ExporterType { get; private set; }
    public static ExportBulkAction Make() => BuiltIn<ExportBulkAction>("export-selected", "Export selected", "export-bulk", true, "heroicon-m-arrow-down-tray", "gray", bulk: true);
    public ExportBulkAction Exporter<TExporter>() { ExporterType = typeof(TExporter); return this; }
}
