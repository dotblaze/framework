using DotBlaze.Infolists.Components;
using DotBlaze.Support.Media;
using Microsoft.AspNetCore.Html;

namespace DotBlaze.Panel;

public static class MediaViews
{
    public static IHtmlContent Entry(ComponentView view)
    {
        var entry = (MediaEntry)view.Component;
        var items = entry.Media(view.Schema.Record is null ? entry.DefaultState : entry.State(view.Schema.Record));
        return new HtmlContentBuilder().AppendHtml(SchemaViews.EntryStart(view, "media"))
            .AppendHtml(items.Count == 0 ? SchemaViews.Placeholder(entry) : Gallery(items, entry.DiskName, entry.LabelText))
            .AppendHtml(SchemaViews.EntryEnd(view));
    }

    public static IHtmlContent Gallery(IReadOnlyList<MediaItem> items, string? disk = null, string label = "Files")
    {
        var gallery = new HtmlTag("div").Class("db-media-gallery").Attr("data-db-media", "").Attr("role", "group").Attr("aria-label", label);
        foreach (var item in MediaItems.Read(items))
        {
            var url = item.Url ?? Storage.Disk(disk).Url(item.Path!);
            MediaItem.ValidateUrl(url);
            var name = string.IsNullOrWhiteSpace(item.Name) ? (item.Path ?? new Uri(new Uri("https://media.invalid"), url).AbsolutePath).Split('/').Last() : item.Name;
            if (string.IsNullOrWhiteSpace(name)) name = "File";
            var data = new { url, name, kind = item.Kind, caption = item.Caption, mimeType = item.MimeType };
            var link = new HtmlTag("a").Class("db-media-card").Attr("href", url).Attr("target", "_blank").Attr("rel", "noopener noreferrer")
                .Attr("data-media-item", PanelFields.Json(data)).Attr("aria-label", "View " + name).Attr("aria-haspopup", "dialog");
            var preview = new HtmlTag("span").Class("db-media-thumbnail");
            var thumbnail = item.ThumbnailUrl ?? (item.Kind == "image" ? url : null);
            if (thumbnail is not null) preview.Html(new HtmlTag("img").Attr("src", thumbnail).Attr("alt", "").Attr("loading", "lazy").Attr("referrerpolicy", "no-referrer"));
            else preview.Html(PanelIcons.Svg(item.Kind switch { "video" => "o-film", "audio" => "o-musical-note", "pdf" => "o-document-text", _ => "o-document" }, "fi-icon-lg"));
            link.Html(preview).Html(new HtmlTag("span").Class("db-media-name").Text(name));
            if (item.Size is { } bytes) link.Html(new HtmlTag("span").Class("db-media-meta").Text(bytes < 1024 ? $"{bytes} B" : bytes < 1048576 ? $"{bytes / 1024d:0.#} KB" : $"{bytes / 1048576d:0.#} MB"));
            if (item.Caption is { Length: > 0 } caption) link.Html(new HtmlTag("span").Class("db-media-meta").Text(caption));
            gallery.Html(link);
        }
        if (items.Count == 0) gallery.Html(new HtmlTag("p").Class("db-media-meta").Text("No files."));
        return gallery;
    }
}
