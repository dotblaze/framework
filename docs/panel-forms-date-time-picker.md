# Date-time picker

- [Options and behavior](#options-and-behavior)

Choose a date, time or combined timestamp. Configure display formatting separately from the stored value.

Pass this field to `schema.Components(...)` in the resource’s `Form()` method.

```csharp
DateTimePicker.Make("PublishAt").Native(false).Seconds(false).DisplayFormat("d M Y H:i").After("ReleaseDate");
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/field-publishat-dark.png">
  <img src="images/panel/field-publishat.png" width="268" alt="PublishAt field rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
DatePicker.Make("ReleaseDate").MinDate("2020-01-01").MaxDate("2035-12-31");
DateTimePicker.Make("PublishAt").Native(false).Seconds(false).DisplayFormat("d M Y H:i").FirstDayOfWeek(1);
TimePicker.Make("OpensAt").Seconds(false);
DatePicker.Make("Day").Native(false).DisabledDates("2026-12-25", "2026-12-26");
```

Pickers use the browser's native input by default. `Native(false)` opens a calendar (flatpickr), and `DisplayFormat` uses flatpickr tokens. The stored value is always ISO (`2026-05-02`, `2026-05-02T09:30`, `09:30`). It can be converted to `DateTime`, `DateOnly`, `TimeOnly`, `TimeSpan` or `DateTimeOffset`. The showcase also declares `ReleaseDate`, the field used by `After(...)`.

[View FormShowcaseResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs)
