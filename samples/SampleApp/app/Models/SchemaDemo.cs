namespace SampleApp.Models;

/// <summary>The record of the schemas showcase resource (layouts and infolist entries).</summary>
public class SchemaDemo : Model<SchemaDemo>
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string Status { get; set; } = "draft";
    public bool IsFeatured { get; set; }
    public decimal Price { get; set; }
    public string Color { get; set; } = "#f59e0b";
    public string? Website { get; set; }
    public string Tags { get; set; } = "";
    public string? Bio { get; set; }
    public string Settings { get; set; } = "{}";
    public string Payload { get; set; } = "{}";
    public string Milestones { get; set; } = "[]";
    public string? AvatarUrl { get; set; }
    public DateTime? LaunchedAt { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
