using System.Globalization;
using DotBlaze.Support.Maps;

namespace DotBlaze.Tables.Columns;

public sealed class MapColumn : Column, IMapComponent
{
    MapColumn(string name) : base(name) { MapOptions.SetHeight("150px"); WidthValue = "250px"; }
    public static MapColumn Make(string name) => new(name);
    public MapOptions MapOptions { get; } = new();
    public MapColumn DefaultCenter(double latitude, double longitude) { MapOptions.SetCenter(latitude, longitude); return this; }
    public MapColumn DefaultZoom(int zoom) { MapOptions.SetZoom(zoom); return this; }
    public MapColumn MapHeight(string height) { MapOptions.SetHeight(height); return this; }
    public MapColumn MapHeight(int pixels) => MapHeight(pixels.ToString(CultureInfo.InvariantCulture));
    public MapColumn MapWidth(string width) { WidthValue = MapOptions.CssLength(width); return this; }
    public MapColumn MapWidth(int pixels) => MapWidth(pixels.ToString(CultureInfo.InvariantCulture));
    public MapColumn Tiles(string url, string attribution, int maxZoom = 19) { MapOptions.SetTiles(url, attribution, maxZoom); return this; }
    public MapColumn PhotonUrl(string url) { MapOptions.SetPhotonUrl(url); return this; }
    /// <summary>Validated point JSON for the renderer; takes the raw column state.</summary>
    public string MapStateJson(object? state) => MapState.Point(MapState.FromValue(state)).GetRawText();
}
