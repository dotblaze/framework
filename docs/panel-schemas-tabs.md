# Tabs

Split a long schema into labeled panels while retaining one form and one set of field names.

```csharp
Tabs.Make("Settings",
    Tab.Make("General").Icon("heroicon-o-cog-6-tooth").Schema(TextInput.Make("Name")),
    Tab.Make("Notifications").Badge(3, "danger").Schema(Toggle.Make("ReceiveUpdates")))
    .ActiveTab(2)                    // counted from 1
    .PersistTabInQueryString()       // ?tab=notifications
    .Vertical()                      // tab list on the left
    .Contained(false)                // tab list as a floating pill bar
```

Tabs are ARIA tabs (arrow keys, Home/End). All tabs stay in the form, so saving validates every field; tabs with
errors are marked, and the first one opens.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/schemas-tab-details-dark.png">
  <img src="images/panel/schemas-tab-details.png" alt="The Details tab with a fieldset and collapsible sections">
</picture>

[View SchemaDemoResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Schemas/SchemaDemoResource.cs)
