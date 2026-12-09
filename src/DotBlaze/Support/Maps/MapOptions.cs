using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace DotBlaze.Support.Maps;

public interface IMapComponent
{
    MapOptions MapOptions { get; }
}

public readonly record struct MapPoint(
    [property: JsonPropertyName("lat")] double Latitude,
    [property: JsonPropertyName("lng")] double Longitude);

/// <summary>Shared Leaflet options. URLs are browser endpoints, never fetched by the server.</summary>
public sealed class MapOptions
{
    public MapPoint Center { get; private set; } = new(0, 0);
    public int Zoom { get; private set; } = 2;
    public string Height { get; private set; } = "400px";
    public string TileUrl { get; private set; } = "https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png";
    public string TileAttribution { get; private set; } = "© OpenStreetMap contributors";
    public int MaxZoom { get; private set; } = 19;
    public string PhotonUrl { get; private set; } = "https://photon.komoot.io/api/";

    public void SetCenter(double latitude, double longitude)
    {
        if (!double.IsFinite(latitude) || latitude is < -90 or > 90 || !double.IsFinite(longitude) || longitude is < -180 or > 180)
            throw new ArgumentOutOfRangeException(nameof(latitude), "Use latitude -90 to 90 and longitude -180 to 180.");
        Center = new(latitude, longitude);
    }
    public void SetZoom(int zoom) { ArgumentOutOfRangeException.ThrowIfNegative(zoom); ArgumentOutOfRangeException.ThrowIfGreaterThan(zoom, 22); Zoom = zoom; }
    public void SetHeight(string height) => Height = CssLength(height);
    public void SetTiles(string url, string attribution, int maxZoom = 19)
    {
        var safeUrl = HttpUrl(url);
        ArgumentNullException.ThrowIfNull(attribution);
        ArgumentOutOfRangeException.ThrowIfNegative(maxZoom);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxZoom, 22);
        TileUrl = safeUrl; TileAttribution = attribution; MaxZoom = maxZoom;
    }
    public void SetPhotonUrl(string url) => PhotonUrl = HttpUrl(url);

    public static string CssLength(string value) => value is not null && Regex.IsMatch(value, @"\A\d{1,5}(\.\d{1,3})?(px|rem|em|%|vh|vw)?\z")
        ? (char.IsDigit(value[^1]) ? value + "px" : value)
        : throw new ArgumentException("Use a CSS length such as 400px or 24rem.", nameof(value));

    static string HttpUrl(string value)
    {
        // Leaflet's host placeholder is not a valid URI host until expanded.
        var check = value?.Replace("{s}", "a", StringComparison.Ordinal);
        if (value is null || value.Any(char.IsControl) || !Uri.TryCreate(check, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https") || uri.Host.Length == 0 || uri.UserInfo.Length != 0)
            throw new ArgumentException("Use an absolute http(s) URL without credentials.", nameof(value));
        return value;
    }
}
