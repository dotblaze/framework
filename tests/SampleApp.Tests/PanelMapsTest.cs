using System.Net;
using DotBlaze;
using DotBlaze.Forms.Components;
using DotBlaze.Panel;
using SampleApp.Models;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class PanelMapsTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Map_resource_roundtrips_points_geometry_and_previews_and_rejects_invalid_state()
    {
        var browser = await app.SignUp("panel-maps@example.test");
        var form = await browser.GetStringAsync("/admin/maps/create");
        Assert.Contains("data-db-map", form);
        Assert.Contains("data-map-search", form);
        Assert.Contains("data-map-locate", form);
        foreach (var asset in new[] { "maps.js", "maps.css" })
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/_components/" + asset)).StatusCode);
        const string point = "{\"lat\":-6.2,\"lng\":106.8}";
        const string geometry = "{\"type\":\"FeatureCollection\",\"features\":[{\"type\":\"Feature\",\"properties\":{},\"geometry\":{\"type\":\"Point\",\"coordinates\":[106.8,-6.2]}}]}";
        var data = new Dictionary<string, string> { ["Name"] = "Map test", ["Address"] = "Example location", ["Location"] = point, ["MeetingPoint"] = point, ["ServiceArea"] = geometry };
        var created = await browser.Submit("/admin/maps/create", "/admin/maps/create", data);
        Assert.Equal("/admin/maps", created.Location());
        var record = await app.Run(() => MapLocation.Where(m => m.Name == "Map test").FirstOrFail());
        Assert.Equal(point, record.Location);
        Assert.Equal(geometry, record.ServiceArea);
        Assert.Contains("data-db-map", await browser.GetStringAsync("/admin/maps"));
        Assert.Contains("data-db-map", await browser.GetStringAsync($"/admin/maps/{record.Id}"));
        Assert.Contains("106.8", await browser.GetStringAsync($"/admin/maps/{record.Id}/edit"));
        data["Location"] = "{\"lat\":91,\"lng\":0}";
        var invalid = await browser.Submit($"/admin/maps/{record.Id}/edit", $"/admin/maps/{record.Id}/edit", data);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);
        await app.AssertDatabaseHas("map_locations", new { id = record.Id, location = point });
        var other = await app.SignUp("panel-maps-other@example.test");
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/admin/maps/{record.Id}/edit")).StatusCode);
    }

    [Fact]
    public void Split_coordinate_state_hydrates_and_never_writes_disabled_or_hidden_targets()
    {
        var map = MapPicker.Make("Position").LatitudeField("Lat").LongitudeField("Lng");
        var latitude = TextInput.Make("Lat").Numeric(); var longitude = TextInput.Make("Lng").Numeric();
        var schema = DotBlaze.Schemas.Schema.Make().Components(map, latitude, longitude);
        var values = new Dictionary<string, string> { ["Lat"] = "12", ["Lng"] = "34" };
        MapFormState.Hydrate([map, latitude, longitude], values);
        Assert.Contains("12", values["Position"]);
        values["Position"] = "{\"lat\":56,\"lng\":78}";
        MapFormState.Apply(schema, values);
        Assert.Equal("56", values["Lat"]); Assert.Equal("78", values["Lng"]);
        latitude.Disabled(); values["Position"] = "{\"lat\":1,\"lng\":2}";
        MapFormState.Apply(schema, values); Assert.Equal("56", values["Lat"]); Assert.Equal("78", values["Lng"]);
        latitude.Disabled(false).Visible(false);
        MapFormState.Apply(schema, values); Assert.Equal("56", values["Lat"]);
    }
}
