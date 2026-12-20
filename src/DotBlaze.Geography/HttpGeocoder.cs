using System.Net.Http.Json;

namespace DotBlaze.Geography;

/// <summary>Host-configured HTTPS endpoint accepting { address } and returning { latitude, longitude } or null.</summary>
public sealed class HttpGeocoder(HttpClient client, Uri endpoint) : IGeocoder
{
    sealed record Coordinates(double? Latitude, double? Longitude);

    public async Task<Point?> Locate(string address, CancellationToken cancellationToken = default)
    {
        if (!endpoint.IsAbsoluteUri || endpoint.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(endpoint.UserInfo))
            throw new ArgumentException("Configure an HTTPS geocoding endpoint.");
        if (string.IsNullOrWhiteSpace(address) || address.Length > 500) throw new ArgumentException("Invalid address.");
        using var response = await client.PostAsJsonAsync(endpoint, new { address }, cancellationToken);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<Coordinates>(cancellationToken);
        if (result == null) return null;
        return result is { Latitude: double lat, Longitude: double lon }
            ? new Point(lat, lon) : throw new InvalidDataException("Incomplete coordinates.");
    }
}
