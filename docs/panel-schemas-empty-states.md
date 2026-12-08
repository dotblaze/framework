# Empty states

Show an empty-state component where a schema has no content to display.

```csharp
EmptyState.Make("No invoices yet").Description("They appear once billed.").Icon("heroicon-o-document").Contained(false);
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/schema-empty-state-dark.png">
  <img src="images/panel/schema-empty-state.png" width="848" alt="The empty invoices section of a record">
</picture>

[View SchemaDemoResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Schemas/SchemaDemoResource.cs)
