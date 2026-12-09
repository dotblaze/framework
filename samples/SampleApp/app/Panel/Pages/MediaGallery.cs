using DotBlaze.Infolists.Components;
using DotBlaze.Panel;
using DotBlaze.Panel.Pages;
using SampleApp.Panel.Widgets;

namespace SampleApp.Panel.Pages;

public sealed class MediaGallery : Page
{
    public override string? NavigationGroup => "Showcase";
    public override string? NavigationIcon => "heroicon-o-photo";
    public override string? View => "panel.media-gallery";
    public override IReadOnlyList<Type> GetHeaderWidgets() => [typeof(SampleMedia)];
    public SchemaView Infolist => SchemaView.ForRecord(
        [MediaEntry.Make("Attachments").Label("Media infolist").HelperText("The same viewer, rendered by an infolist entry.")],
        new { Attachments = SampleMedia.Files });
}
