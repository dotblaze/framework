using DotBlaze.Actions;
using DotBlaze.Forms.Components;
using DotBlaze.Panel.Resources.Pages;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using SampleApp.Models;
using Schema = DotBlaze.Schemas.Schema;

namespace SampleApp.Panel.Resources.Showcase.Appointments;

public sealed class AppointmentResource : DotBlaze.Panel.Resources.Resource<Appointment>
{
    public override string Label => "Appointments";
    public override string Slug => "appointments";
    public override string NavigationGroup => "Showcase";
    public override Query<Appointment> GetQuery() => Appointment.Where(a => a.UserId == (long)Auth.Id()!);
    protected override Appointment NewModel() => new() { UserId = (long)Auth.Id()!, StartsAt = DateTime.Today.AddHours(9), EndsAt = DateTime.Today.AddHours(10) };
    public override Task<bool> CanView() => Task.FromResult(Auth.User<User>()?.EmailVerifiedAt is not null);
    public override Task<bool> CanCreate() => CanView();
    protected override async Task<bool> CanViewRecord(Appointment record) => await CanView() && record.UserId == (long)Auth.Id()!;
    protected override Task<bool> CanEdit(Appointment record) => CanViewRecord(record);
    protected override Task<bool> CanDelete(Appointment record) => CanViewRecord(record);
    public override IReadOnlyDictionary<string, PageRegistration> GetPages() => new Dictionary<string, PageRegistration>
    {
        ["index"] = Page.Route<ListAppointments>("/"),
        ["create"] = Page.Route<CreateAppointment>("/create"),
        ["edit"] = Page.Route<EditAppointment>("/{record}/edit")
    };
    public override Schema Form(Schema schema) => schema.Components(
        TextInput.Make("Title").Required().MaxLength(255),
        DateTimePicker.Make("StartsAt").Required().Rule(AllDayBoundary),
        DateTimePicker.Make("EndsAt").Required().After("StartsAt").Rule(AllDayBoundary).HelperText("End is exclusive. For an all-day event, use midnight of the following day."),
        Toggle.Make("AllDay"),
        Select.Make("Room").Options(new Dictionary<string, string> { ["room-a"] = "Room A", ["room-b"] = "Room B" }).Required()
    );
    static string? AllDayBoundary(string value, IReadOnlyDictionary<string, string> state) =>
        state.GetValueOrDefault("AllDay") is "true" or "1" or "on" && DateTime.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date) && date.TimeOfDay != TimeSpan.Zero
            ? "All-day appointments must start and end at midnight." : null;

    public override Table<Appointment> Table(Table<Appointment> table) => table.Columns(
        TextColumn.Make("Title").Searchable(), TextColumn.Make("StartsAt").Sortable(), TextColumn.Make("EndsAt"), TextColumn.Make("Room")
    ).RecordActions(EditAction.Make(), DeleteAction.Make());
}
public sealed class ListAppointments : ListRecords<AppointmentResource>;
public sealed class CreateAppointment : CreateRecord<AppointmentResource>;
public sealed class EditAppointment : EditRecord<AppointmentResource>;
