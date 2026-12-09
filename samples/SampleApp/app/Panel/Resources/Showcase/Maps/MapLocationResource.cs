using DotBlaze.Actions;
using DotBlaze.Forms.Components;
using DotBlaze.Infolists.Components;
using DotBlaze.Panel.Resources.Pages;
using DotBlaze.Schemas.Components;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using SampleApp.Models;
using Schema = DotBlaze.Schemas.Schema;

namespace SampleApp.Panel.Resources.Showcase.Maps;

public sealed class MapLocationResource : DotBlaze.Panel.Resources.Resource<MapLocation>
{
    public override string Label => "Maps";
    public override string Slug => "maps";
    public override string NavigationGroup => "Showcase";
    public override Query<MapLocation> GetQuery() => MapLocation.Where(record => record.UserId == (long)Auth.Id()!);
    protected override MapLocation NewModel() => new() { UserId = (long)Auth.Id()! };
    public override Task<bool> CanView() => Task.FromResult(Auth.User<User>()?.EmailVerifiedAt is not null);
    public override Task<bool> CanCreate() => CanView();
    protected override async Task<bool> CanViewRecord(MapLocation record) => await CanView() && record.UserId == (long)Auth.Id()!;
    protected override Task<bool> CanEdit(MapLocation record) => CanViewRecord(record);
    protected override Task<bool> CanDelete(MapLocation record) => CanViewRecord(record);
    public override IReadOnlyDictionary<string, PageRegistration> GetPages() => new Dictionary<string, PageRegistration>
    {
        ["index"] = Page.Route<ListMapLocations>("/"),
        ["create"] = Page.Route<CreateMapLocation>("/create"),
        ["view"] = Page.Route<ViewMapLocation>("/{record}"),
        ["edit"] = Page.Route<EditMapLocation>("/{record}/edit")
    };
    public override Schema Form(Schema schema) => schema.Components(
        TextInput.Make("Name").Required().MaxLength(255),
        TextInput.Make("Address").MaxLength(255),
        LocationPicker.Make("Location").AddressField("Address").DefaultCenter(-6.1754, 106.8272).DefaultZoom(12).CoordinateInputs().Required()
            .HelperText("Search is sent to Photon; map tiles come from OpenStreetMap. Location access is optional."),
        Section.Make("Meeting point").Collapsible().Collapsed().Schema(
            MapPicker.Make("MeetingPoint").DefaultCenter(-6.1754, 106.8272).DefaultZoom(12).CoordinateInputs()),
        GeoJsonPicker.Make("ServiceArea").DefaultCenter(-6.1754, 106.8272).DefaultZoom(12)
            .Shapes("polygon", "rectangle", "polyline", "marker").MaxShapes(10).Searchable()
            .HelperText("Draw, edit or delete up to ten shapes. Saved as GeoJSON.")
    );
    public override Schema Infolist(Schema schema) => schema.Components(
        TextEntry.Make("Name"), TextEntry.Make("Address"),
        MapEntry.Make("Location").DefaultZoom(14),
        MapEntry.Make("MeetingPoint").DefaultZoom(14),
        GeoJsonEntry.Make("ServiceArea").DefaultZoom(14)
    );
    public override Table<MapLocation> Table(Table<MapLocation> table) => table
        .Columns(TextColumn.Make("Name").Searchable().Sortable(), MapColumn.Make("Location").MapWidth(200).MapHeight(120).DefaultZoom(13), TextColumn.Make("Address"))
        .RecordActions(ViewAction.Make(), EditAction.Make(), DeleteAction.Make());
}
public sealed class ListMapLocations : ListRecords<MapLocationResource>;
public sealed class CreateMapLocation : CreateRecord<MapLocationResource>;
public sealed class ViewMapLocation : ViewRecord<MapLocationResource>;
public sealed class EditMapLocation : EditRecord<MapLocationResource>;
