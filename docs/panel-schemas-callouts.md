# Callouts

Place an explanation or status message beside the fields it concerns.

```csharp
Callout.Make("Payment overdue").Description("Pay before Friday to keep access.").Danger()   // Info, Success, Warning, Danger
Callout.Make("Note").Color("primary").Icon("heroicon-o-light-bulb").Footer(Text.Make("Learn more"))
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/schema-callout-dark.png">
  <img src="images/panel/schema-callout.png" width="896" alt="An informational callout above the sample form">
</picture>

[View SchemaDemoResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Schemas/SchemaDemoResource.cs)
