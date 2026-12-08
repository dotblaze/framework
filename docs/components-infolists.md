# Standalone infolists

After [standalone setup](components.md), declare an infolist with the existing entry/schema builders and an authorized record callback:

```csharp
host.Infolist("account", Schema.Make().Columns(2).Components(
    TextEntry.Make("Name"), TextEntry.Make("Email")),
    () => Task.FromResult<object?>(Auth.User<User>()));
```

```html
{{ await ComponentViews.Infolist(Html, Model, "account") }}
```

Use `using Schema = DotBlaze.Schemas.Schema;` and `using DotBlaze.Infolists.Components;`. The record callback runs on the server when rendered; reload and authorize any record selected by an ID. Do not store sensitive records in writable browser state.

Entries reuse the Panel entry renderers, formatting, layouts, conditional visibility and custom logical Blade views. Output remains encoded unless the configured entry explicitly renders trusted/sanitized HTML. Infolists have no editable state or automatic persistence.

[Sample account infolist](../samples/SampleApp/app/Live/StandaloneComponents.cs).
