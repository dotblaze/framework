# Distances and geocoding

Measure a distance across the antimeridian and convert a place name to coordinates through an HTTP adapter. The example uses an in-process response so it works offline.

[DotBlaze.Geography](../src/DotBlaze.Geography) · [Package directory](package-directory.md)

- [Installation and prerequisites](#setup)
- [Integration steps](#usage)
- [Complete example](#complete-example)
- [API reference](#api)
  - [Open-Meteo](#api-openmeteo)
- [Troubleshooting](#troubleshooting)
- [Verification and related guides](#verification)

<a name="setup"></a>

## Installation and prerequisites

This package is a [local preview](package-directory.md#local-previews). Use a feed containing matching builds. Target .NET 10 and the DotBlaze 1.5.x line used in this checkout. In an application that does not yet reference this package, run the following from its project directory.

```shell
dotnet add package DotBlaze.Geography
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Geography/DotBlaze.Geography.csproj
```

Coordinates are latitude followed by longitude, in degrees. Supply an absolute HTTPS endpoint without embedded user credentials. For live use, configure authentication, timeout and disabled redirects on a host-managed client.

<a name="usage"></a>

## Integration steps

1. Call `KilometersTo` for great-circle distance. Route planning or travel time requires a separate service.
2. Send a nonblank address up to 500 characters. `Locate` posts JSON containing `address`. The transport below asserts the method and request body.
3. Return numeric `latitude` and `longitude`, or JSON `null` for no match. Check for null before measuring. Forward the request cancellation token to `Locate` in a controller.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/GeographyGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. This example uses the test project for assertions and needs no running web server.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Geography;

namespace SampleApp.Tests;

public sealed class GeographyGuideTest
{
    sealed class GeoTransport : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Contains("Jakarta", await request.Content!.ReadAsStringAsync(token));
            return new() { Content = new StringContent("""{"latitude":-6.2,"longitude":106.8}""") };
        }
    }

    [Fact]
    public async Task Exercise()
    {
        var origin = new Point(0, 179);
        Assert.InRange(origin.KilometersTo(new(0, -179)), 222, 223);
        Assert.Throws<ArgumentOutOfRangeException>(() => new Point(double.NaN, 0));
        using var client = new HttpClient(new GeoTransport());
        var lookup = new HttpGeocoder(client, new Uri("https://geo.example.test/find"));
        Assert.Equal(new Point(-6.2, 106.8), await lookup.Locate("Jakarta"));
        await Assert.ThrowsAsync<ArgumentException>(() => lookup.Locate(" "));
    }
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~GeographyGuideTest
```

The endpoints two degrees apart are about 222 km apart. The fake returns Jakarta coordinates without outbound traffic. For the optional sample command, configure `operations__geocoder_url` and run `dotblaze editorial:locate Jakarta` in SampleApp using a public place name.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Geography`. The linked declarations include implementation details and any additional members.

<a name="api-point"></a>

### [`Point`](../src/DotBlaze.Geography/Geography.cs)

```text
Point(double latitude, double longitude)
double KilometersTo(Point other)
```

<a name="api-httpgeocoder"></a>

### [`HttpGeocoder`](../src/DotBlaze.Geography/HttpGeocoder.cs)

```text
HttpGeocoder(HttpClient client, Uri endpoint)
Task<Point?> Locate(string address, CancellationToken cancellationToken = default)
```

<a name="api-openmeteo"></a>

### [`OpenMeteoGeocoder`](../src/DotBlaze.Geography/OpenMeteoGeocoder.cs)

Use this adapter for public place names. It sends the trimmed name as an escaped query parameter to the Open-Meteo geocoding endpoint. Avoid private addresses and user identifiers. The first match supplies the coordinates. An empty result returns null. An incomplete match throws `InvalidDataException`.

```csharp
using DotBlaze.Geography;

using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
var place = await new OpenMeteoGeocoder(client).Locate("Jakarta");
Console.WriteLine(place?.ToString() ?? "No match");
```

The [offline test](../tests/SampleApp.Tests/BusinessTest.cs) checks the encoded query and incomplete results. The [live check](integration-checks.md#providers) located Jakarta within 50 km of the reference point.

<a name="troubleshooting"></a>

## Troubleshooting

- **InvalidDataException.** The response supplied only one coordinate. Adapt the provider response to the flat object contract.
- **Lookup fails before transport.** Check the scheme, embedded credentials and address length. Distinguish HTTP failures from a successful null result.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/BusinessTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~BusinessTest.Geocoder_and_monthly
```

[Http client](http-client.md)
