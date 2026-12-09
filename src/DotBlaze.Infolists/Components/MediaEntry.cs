using DotBlaze.Support.Media;

namespace DotBlaze.Infolists.Components;

/// <summary>A read-only mixed-file gallery with the shared media viewer.</summary>
public sealed class MediaEntry : Entry<MediaEntry>
{
    MediaEntry(string name) : base(name) { }
    public static MediaEntry Make(string name) => new(name);
    public string? DiskName { get; private set; }
    public MediaEntry Disk(string disk) { DiskName = disk; return this; }
    public IReadOnlyList<MediaItem> Media(object? state) => MediaItems.Read(state);
}
