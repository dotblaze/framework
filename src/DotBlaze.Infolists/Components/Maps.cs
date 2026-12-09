using System.Globalization;
using DotBlaze.Support.Maps;

namespace DotBlaze.Infolists.Components;

public abstract class MapEntryBase<TSelf> : Entry<TSelf>, IMapComponent where TSelf : MapEntryBase<TSelf>
{
    protected MapEntryBase(string name) : base(name) { }
    public MapOptions MapOptions { get; } = new();
    public TSelf DefaultCenter(double latitude, double longitude) { MapOptions.SetCenter(latitude, longitude); return (TSelf)this; }
    public TSelf DefaultZoom(int zoom) { MapOptions.SetZoom(zoom); return (TSelf)this; }
    public TSelf MapHeight(string height) { MapOptions.SetHeight(height); return (TSelf)this; }
    public TSelf MapHeight(int pixels) => MapHeight(pixels.ToString(CultureInfo.InvariantCulture));
    public TSelf Tiles(string url, string attribution, int maxZoom = 19) { MapOptions.SetTiles(url, attribution, maxZoom); return (TSelf)this; }
    public TSelf PhotonUrl(string url) { MapOptions.SetPhotonUrl(url); return (TSelf)this; }
    /// <summary>Validated JSON for the map renderer; malformed stored data is never silently discarded.</summary>
    public abstract string MapStateJson(object? state);
}

public sealed class MapEntry : MapEntryBase<MapEntry>
{
    MapEntry(string name) : base(name) { }
    public static MapEntry Make(string name) => new(name);
    public override string MapStateJson(object? state) => MapState.Point(MapState.FromValue(state)).GetRawText();
}

public sealed class GeoJsonEntry : MapEntryBase<GeoJsonEntry>
{
    GeoJsonEntry(string name) : base(name) { }
    public static GeoJsonEntry Make(string name) => new(name);
    public override string MapStateJson(object? state) => MapState.GeoJson(MapState.FromValue(state)).GetRawText();
}
