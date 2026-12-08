# Prime components

Add display-only content to a schema alongside interactive fields.

```csharp
Text.Make("Draft").Badge().Color("warning")
Text.Make(state => $"Hello {state.Get("Name")}").Size("lg").Weight("semibold")   // state: Record, Values, Operation
Text.Make("sk_live_123").FontFamily("mono").Copyable(message: "Key copied")
Icon.Make("heroicon-o-check-circle").Color("success").Size("lg").Tooltip("Verified")
Image.Make("/images/logo.png", "Logo").ImageHeight("3rem").Circular()
UnorderedList.Make("First", "Second", "Third")                 // or components
RichContent.Make("<p>Sanitized <strong>HTML</strong></p>")    // scripts, handlers, unsafe URLs removed
RichContent.Markdown("**Markdown** (raw HTML stripped)")
```

[View SchemaDemoResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Schemas/SchemaDemoResource.cs)
