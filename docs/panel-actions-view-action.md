# View action

Show a read-only record without leaving the table. A view modal uses the same infolist as the view page.

```csharp
table.RecordActions(ViewAction.Make().Modal());
```

The action checks `CanViewRecord`. Omit `Modal()` to link to the resource’s registered view page.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/actions-view-modal-dark.png">
  <img src="images/panel/actions-view-modal.png" alt="A view modal">
</picture>

[View ShowcaseTaskResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Actions/ShowcaseTaskResource.cs)
