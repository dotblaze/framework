using System.Text.Json;
using DotBlaze.Forms.Components;
using DotBlaze.Infolists.Components;
using DotBlaze.Support.Maps;
using DotBlaze.Tables.Columns;

namespace DotBlaze.Tests;

public class MapsTest
{
    static readonly IReadOnlyDictionary<string, string> State = new Dictionary<string, string>();
    const string Point = "{\"lat\":51.5,\"lng\":-0.12}";
    const string Rectangle = "[[[0,0],[1,0],[1,1],[0,1],[0,0]]]";
    static string Collection(string type, string coordinates, string properties = "{}") =>
        "{\"type\":\"FeatureCollection\",\"features\":[{\"type\":\"Feature\",\"properties\":" + properties + ",\"geometry\":{\"type\":\"" + type + "\",\"coordinates\":" + coordinates + "}}]}";

    [Fact]
    public void Point_fields_preserve_concrete_fluent_types_and_defaults()
    {
        MapPicker map = MapPicker.Make("Position").Label("Map").DefaultCenter(51.5, -0.12).DefaultZoom(12).MapHeight(300)
            .Draggable(false).ClickToPlace(false).CoordinateInputs().LatitudeField("Latitude").LongitudeField("Longitude");
        LocationPicker location = LocationPicker.Make("Location").Required().DefaultCenter(1, 2).Draggable().Searchable().LocateUser().AddressField("Address");
        Assert.Equal(new MapPoint(51.5, -0.12), map.MapOptions.Center);
        Assert.Equal("300px", map.MapOptions.Height);
        Assert.Equal(12, map.MapOptions.Zoom);
        Assert.False(map.IsDraggable);
        Assert.False(map.CanClickToPlace);
        Assert.True(map.ShowsCoordinateInputs);
        Assert.True(location.IsSearchable);
        Assert.True(location.CanLocateUser);
        Assert.Equal("Address", location.AddressFieldName);
        Assert.Equal("https://photon.komoot.io/api/", location.MapOptions.PhotonUrl);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("false")]
    [InlineData("\"null\"")]
    [InlineData("{\"lat\":\"1\",\"lng\":2}")]
    [InlineData("{\"lat\":91,\"lng\":2}")]
    [InlineData("{\"lat\":1,\"lng\":181}")]
    [InlineData("{\"lat\":1e999,\"lng\":2}")]
    [InlineData("{\"lat\":1,\"lng\":2,\"lat\":3}")]
    [InlineData("{\"lat\":1,\"lng\":2,\"extra\":3}")]
    [InlineData("{\"lat\":1,\"lng\":2,}")]
    [InlineData("not-json")]
    public async Task Point_validation_rejects_tampered_state_even_when_optional(string value)
    {
        var field = MapPicker.Make("Position");
        Assert.NotNull(await field.ValidateAsync(value, State));
        Assert.Throws<FormatException>(() => field.ConvertValue(value, typeof(string)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("null")]
    [InlineData(" null \n")]
    public void Point_null_is_optional_but_required_is_enforced(string value)
    {
        Assert.Null(MapPicker.Make("Position").Validate(value, State));
        Assert.NotNull(MapPicker.Make("Position").Required().Validate(value, State));
        Assert.Equal("null", MapPicker.Make("Position").ConvertValue(value, typeof(string)));
        Assert.Null(MapPicker.Make("Position").ConvertValue(value, typeof(JsonElement?)));
    }

    [Fact]
    public void Point_round_trips_strings_json_and_model_objects()
    {
        var field = MapPicker.Make("Position");
        Assert.Equal(Point, field.ReadValue(new MapPoint(51.5, -0.12)));
        var json = Assert.IsType<JsonElement>(field.ConvertValue(Point, typeof(JsonElement)));
        Assert.Equal(Point, field.ReadValue(json));
        Assert.Equal(Point, field.ConvertValue(Point, typeof(string)));
        Assert.Equal(typeof(JsonElement), field.ItemValueType);
        Assert.Throws<InvalidCastException>(() => field.ConvertValue(Point, typeof(int)));
        Assert.Null(field.Validate("{\"lat\":-90,\"lng\":180}", State));
    }

    [Fact]
    public void Split_coordinates_are_validated_derived_and_cleared_server_side()
    {
        var field = LocationPicker.Make("Position").LatitudeField("Latitude").LongitudeField("Longitude");
        var state = new Dictionary<string, string> { ["Latitude"] = "89", ["Longitude"] = "179" };
        field.WriteSplitState(state, Point);
        Assert.Equal("51.5", state["Latitude"]);
        Assert.Equal("-0.12", state["Longitude"]);
        Assert.Equal(Point, field.ReadSplitState(state));
        Assert.Throws<FormatException>(() => field.WriteSplitState(state, "{}"));
        Assert.Equal("51.5", state["Latitude"]);
        field.WriteSplitState(state, "null");
        Assert.Equal("", state["Latitude"]);
        Assert.Equal("null", field.ReadSplitState(state));
        state["Latitude"] = "1";
        Assert.Throws<FormatException>(() => field.ReadSplitState(state));
        Assert.Throws<ArgumentException>(() => MapPicker.Make("Position").LatitudeField("Position"));
    }

    [Theory]
    [InlineData("Point", "[1,2]")]
    [InlineData("LineString", "[[1,2],[3,4]]")]
    [InlineData("Polygon", Rectangle)]
    public void Geojson_round_trip_preserves_properties_and_geometry(string type, string coordinates)
    {
        var field = GeoJsonPicker.Make("Area");
        var json = Collection(type, coordinates, "{\"name\":\"Park\",\"nested\":{\"enabled\":true}}");
        Assert.Null(field.Validate(json, State));
        Assert.Equal(json, field.ReadValue(field.ConvertValue(json, typeof(JsonElement))));
        Assert.Equal(json, field.ConvertValue(json, typeof(string)));
        Assert.Equal(typeof(JsonElement), field.ItemValueType);
    }

    [Theory]
    [InlineData("Point", "[1,91]")]
    [InlineData("Point", "[1,2,3]")]
    [InlineData("Point", "[\"1\",2]")]
    [InlineData("Point", "[1e999,2]")]
    [InlineData("LineString", "[[1,2]]")]
    [InlineData("Polygon", "[]")]
    [InlineData("Polygon", "[[[0,0],[1,0],[1,1],[0,1]]]")]
    [InlineData("Polygon", "[[[0,0],[1,0],[0,0]]]")]
    [InlineData("MultiPoint", "[[1,2]]")]
    [InlineData("GeometryCollection", "[]")]
    public void Geojson_rejects_invalid_or_unsupported_geometries(string type, string coordinates) =>
        Assert.NotNull(GeoJsonPicker.Make("Area").Validate(Collection(type, coordinates), State));

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("1")]
    [InlineData("\"null\"")]
    [InlineData("{\"type\":\"FeatureCollection\",\"features\":null}")]
    [InlineData("{\"type\":\"FeatureCollection\",\"features\":[null]}")]
    [InlineData("{\"type\":\"FeatureCollection\",\"features\":[{\"type\":\"Feature\",\"geometry\":null,\"properties\":{}}]}")]
    [InlineData("{\"type\":\"FeatureCollection\",\"features\":[],\"features\":[]}")]
    public void Geojson_rejects_invalid_structure_without_throwing_from_validation(string json) =>
        Assert.NotNull(GeoJsonPicker.Make("Area").Validate(json, State));

    [Fact]
    public void Geojson_enforces_shapes_rectangle_geometry_and_maximum_count()
    {
        var field = GeoJsonPicker.Make("Area").Shapes("rectangle").MaxShapes(1);
        Assert.Null(field.Validate(Collection("Polygon", Rectangle), State));
        Assert.NotNull(field.Validate(Collection("Polygon", "[[[0,0],[1,0],[0,1],[0,0]]]"), State));
        Assert.NotNull(field.Validate(Collection("Point", "[1,2]"), State));
        var feature = MapState.GeoJson(Collection("Polygon", Rectangle)).GetProperty("features")[0].GetRawText();
        var two = "{\"type\":\"FeatureCollection\",\"features\":[" + feature + "," + feature + "]}";
        Assert.NotNull(field.Validate(two, State));
        Assert.Throws<FormatException>(() => field.ConvertValue(two, typeof(string)));
        Assert.NotNull(field.Required().Validate(MapState.EmptyFeatureCollection, State));
        Assert.Null(GeoJsonPicker.Make("Area").Validate(MapState.EmptyFeatureCollection, State));
        Assert.Throws<ArgumentException>(() => field.Shapes("circle"));
    }

    [Fact]
    public void Json_resource_bounds_and_duplicate_nested_members_are_enforced()
    {
        Assert.NotNull(MapPicker.Make("Position").Validate(new string(' ', MapState.MaximumJsonLength + 1), State));
        var deepProperties = new string('[', 30) + "0" + new string(']', 30);
        Assert.NotNull(GeoJsonPicker.Make("Area").Validate(Collection("Point", "[1,2]", "{\"deep\":" + deepProperties + "}"), State));
        Assert.NotNull(GeoJsonPicker.Make("Area").Validate(Collection("Point", "[1,2]", "{\"x\":1,\"x\":2}"), State));
        var line = "[" + string.Join(",", Enumerable.Repeat("[1,2]", MapState.MaximumCoordinates + 1)) + "]";
        Assert.NotNull(GeoJsonPicker.Make("Area").Validate(Collection("LineString", line), State));
    }

    [Fact]
    public void Repeater_saves_map_values_as_json_objects_not_json_strings()
    {
        var repeater = Repeater.Make("Places").Schema(MapPicker.Make("Point"), GeoJsonPicker.Make("Area"));
        var rows = repeater.WriteRows([new() { ["Point"] = Point, ["Area"] = Collection("Point", "[1,2]") }]);
        Assert.Null(repeater.Validate(rows, State));
        var result = Assert.IsType<JsonElement>(repeater.ConvertValue(rows, typeof(JsonElement)));
        Assert.Equal(JsonValueKind.Object, result[0].GetProperty("Point").ValueKind);
        Assert.Equal(51.5, result[0].GetProperty("Point").GetProperty("lat").GetDouble());
        Assert.Equal("FeatureCollection", result[0].GetProperty("Area").GetProperty("type").GetString());
    }

    [Fact]
    public void Display_components_share_options_and_validate_state()
    {
        var entry = MapEntry.Make("Position").Label("Map").DefaultCenter(1, 2).DefaultZoom(7).MapHeight("20rem");
        var geometry = GeoJsonEntry.Make("Area").MapHeight(240);
        var column = MapColumn.Make("Position").DefaultZoom(8).MapHeight(140).MapWidth(220);
        Assert.Equal(Point, entry.MapStateJson(Point));
        Assert.Equal("20rem", entry.MapOptions.Height);
        Assert.Equal("240px", geometry.MapOptions.Height);
        Assert.Equal("220px", column.WidthValue);
        Assert.Equal(Point, column.MapStateJson(new MapPoint(51.5, -0.12)));
        Assert.Equal(MapState.EmptyFeatureCollection, geometry.MapStateJson(MapState.EmptyFeatureCollection));
        Assert.Throws<FormatException>(() => entry.MapStateJson("{}"));
    }

    [Fact]
    public void Options_reject_invalid_coordinates_lengths_and_urls()
    {
        var field = MapPicker.Make("Position").Tiles("https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png", "OSM", 19);
        Assert.Throws<ArgumentOutOfRangeException>(() => field.DefaultCenter(double.NaN, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => field.DefaultZoom(-1));
        Assert.Throws<ArgumentException>(() => field.MapHeight("1px;background:red"));
        Assert.Throws<ArgumentException>(() => field.Tiles("javascript:alert(1)", ""));
        Assert.Throws<ArgumentException>(() => field.PhotonUrl("https://user:pass@example.com/api/"));
        Assert.Throws<ArgumentException>(() => field.PhotonUrl("/proxy"));
    }
}
