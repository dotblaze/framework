using DotBlaze.Support.Media;

namespace DotBlaze.Widgets;

/// <summary>A read-only gallery. Query authorized attachments and use authorized/temporary URLs for private files.</summary>
public abstract class MediaWidget : Widget
{
    public override string ColumnSpan => "full";
    public virtual string? DiskName => null;
    public IReadOnlyList<MediaItem> Items { get; private set; } = [];
    public abstract Task<IReadOnlyList<MediaItem>> GetItems();
    public override async Task Load() => Items = MediaItems.Read(await GetItems());
}
