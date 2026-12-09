using DotBlaze.Forms.Components;
using DotBlaze.Infolists.Components;
using DotBlaze.Support.Maps;
using Microsoft.AspNetCore.Html;

namespace DotBlaze.Panel;

public static class MapViews
{
    static HtmlTag Root(IMapComponent component, string label, bool geo, bool preview, string? value = null)
    {
        var options = component.MapOptions;
        var point = component as IPointMapField;
        var location = component as LocationPicker;
        var geometry = component as GeoJsonPicker;
        var config = new {
            center = new[] { options.Center.Latitude, options.Center.Longitude }, zoom = options.Zoom,
            tiles = options.TileUrl, attribution = options.TileAttribution, maxZoom = options.MaxZoom,
            photonUrl = options.PhotonUrl, geo, preview,
            draggable = point?.IsDraggable ?? false, clickToPlace = point?.CanClickToPlace ?? false,
            latitudeField = point?.LatitudeFieldName, longitudeField = point?.LongitudeFieldName,
            addressField = location?.AddressFieldName, shapes = geometry?.AllowedShapes, maxShapes = geometry?.MaximumShapes
        };
        return new HtmlTag("div").Class("db-map").Attr("data-db-map", "").Attr("data-map-assets", "/_components")
            .Attr("data-map-label", label).Attr("data-map-options", PanelFields.Json(config)).Attr("data-map-state", value);
    }
    static HtmlTag Host(MapOptions options, string label) => new HtmlTag("div").Attr("data-map-host", "").Attr("live:ignore", "")
        .Attr("style", "height:" + options.Height).Attr("role", "region").Attr("aria-label", label);
    static HtmlTag Status() => new HtmlTag("p").Attr("data-map-status", "").Attr("role", "status").Attr("aria-live", "polite").Attr("live:ignore", "").Text("Loading map…");
    static HtmlTag Button(string attribute, string label, bool disabled) => new HtmlTag("button").Class("fi-btn").Attr("type", "button").Attr(attribute, "").Attr("disabled", disabled).Text(label);

    public static IHtmlContent Field(ComponentView view)
    {
        var field = view.Field(); var component = (IMapComponent)field;
        var geo = field is GeoJsonPicker; var locked = field.IsDisabled || field.IsReadOnly;
        var root = Root(component, field.LabelText, geo, false).Attr("data-map-readonly", locked ? "true" : "false");
        var state = PanelFields.State(view).Attr("data-map-state", "");
        root.Html(state);
        var tools = new HtmlTag("div").Class("db-map-tools").Attr("live:ignore", "");
        if (field is LocationPicker { IsSearchable: true } or GeoJsonPicker { IsSearchable: true })
        {
            tools.Html(new HtmlTag("input").Class("fi-input").Attr("type", "search").Attr("data-map-search", "").Attr("aria-label", "Search address")
                .Attr("placeholder", "Search address…").Attr("maxlength", 250).Attr("disabled", locked));
            tools.Html(Button("data-map-search-button", "Search", locked));
        }
        if (field is LocationPicker { CanLocateUser: true }) tools.Html(Button("data-map-locate", "Use my location", locked));
        tools.Html(Button("data-map-clear", "Clear", locked)); root.Html(tools);
        root.Html(new HtmlTag("div").Attr("data-map-results", "").Attr("live:ignore", "").Attr("aria-label", "Address results"));
        root.Html(Host(component.MapOptions, field.LabelText));
        if (field is IPointMapField { ShowsCoordinateInputs: true })
        {
            var coordinates = new HtmlTag("div").Class("db-map-coordinates").Attr("live:ignore", "");
            foreach (var (axis, label, limit) in new[] { ("lat", "Latitude", 90), ("lng", "Longitude", 180) })
                coordinates.Html(new HtmlTag("label").Class("fi-fo-field-label").Text(label).Html(new HtmlTag("input").Class("fi-input").Attr("type", "number").Attr("step", "any")
                    .Attr("min", -limit).Attr("max", limit).Attr("data-map-" + axis, "").Attr("disabled", locked)));
            root.Html(coordinates);
        }
        root.Html(Status());
        return new HtmlContentBuilder().AppendHtml(PanelFields.FieldStart(view, labelFor: false)).AppendHtml(root).AppendHtml(PanelFields.FieldEnd(view));
    }

    public static IHtmlContent Entry(ComponentView view)
    {
        var entry = (Entry)view.Component;
        var state = view.Schema.Record is null ? entry.DefaultState : entry.State(view.Schema.Record);
        return new HtmlContentBuilder().AppendHtml(SchemaViews.EntryStart(view)).AppendHtml(Preview((IMapComponent)entry, state, entry.LabelText, entry is GeoJsonEntry))
            .AppendHtml(SchemaViews.EntryEnd(view));
    }

    public static IHtmlContent Preview(IMapComponent component, object? value, string label, bool geo = false)
    {
        var state = MapState.FromValue(value);
        var root = Root(component, label, geo, true, state);
        if (component is DotBlaze.Tables.Columns.MapColumn column) root.Attr("style", "width:" + column.WidthValue);
        return root.Html(Host(component.MapOptions, label)).Html(Status());
    }
}
