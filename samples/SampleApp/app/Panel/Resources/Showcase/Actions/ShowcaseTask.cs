namespace SampleApp.Panel.Resources.Showcase.Actions;

/// <summary>A soft-deleting model for the actions showcase (restore / force delete / trashed filter).</summary>
public class ShowcaseTask : Model<ShowcaseTask>, ISoftDeletes
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public string Title { get; set; } = "";
    public string Status { get; set; } = "todo";
    public string Notes { get; set; } = "";
    public DateTime? DeletedAt { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
