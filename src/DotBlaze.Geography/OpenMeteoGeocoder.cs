using System.Net.Http.Json;

namespace DotBlaze.Geography;

/// <summary>Look up a public place name with the Open-Meteo geocoding API.</summary>
public sealed class OpenMeteoGeocoder(HttpClient client) : IGeocoder
{
    sealed record Location(double? Latitude, double? Longitude);
    sealed record Response(Location[]? Results);

    public async Task<Point?> Locate(string address, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(address) || address.Length > 500) throw new ArgumentException("Invalid place name.");
        var url = "https://geocoding-api.open-meteo.com/v1/search?count=1&name=" + Uri.EscapeDataString(address.Trim());
        var response = await client.GetFromJsonAsync<Response>(url, cancellationToken)
            ?? throw new InvalidDataException("Expected a geocoding response.");
        if (response.Results is null or []) return null;
        return response.Results[0] is { Latitude: double latitude, Longitude: double longitude }
            ? new Point(latitude, longitude) : throw new InvalidDataException("Incomplete coordinates.");
    }
}
