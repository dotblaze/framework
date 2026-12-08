# Sections

Group related fields under a heading. Choose collapsible sections for optional detail.

```csharp
Section.Make("Profile")
    .Description("Shown on your public page.")
    .Icon("heroicon-o-user")
    .HeaderActions(Text.Make("Required").Badge().Color("warning"))  // header slot: any components
    .FooterActions(Text.Make("Last saved 2 minutes ago"))
    .Aside()            // heading on the left, card on the right
    .Collapsible()      // or .Collapsed() to start closed
    .Compact()          // smaller paddings
    .Secondary()        // gray card
    .Contained(false)   // no card
    .Columns(2)
    .Schema(TextInput.Make("Name"), TextInput.Make("Email"))
```

The collapsed state is kept in the browser and survives live updates (validation, live fields).

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/schemas-tabs-dark.png">
  <img src="images/panel/schemas-tabs.png" alt="Schemas: Tabs, sections and wizards.">
</picture>

[View SchemaDemoResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Schemas/SchemaDemoResource.cs)
