namespace DotBlaze.Excel;

public enum ExportFormat { Csv, Xlsx }
public sealed record ExportFile(byte[] Content, string Name, string ContentType);
