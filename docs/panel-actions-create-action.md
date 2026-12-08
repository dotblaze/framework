# Create action

Add a create action to a list page header. By default it links to the resource’s registered create page. Call `Modal()` to open the resource form in place.

```csharp
public override IReadOnlyList<DotBlaze.Actions.Action> GetHeaderActions() =>
    [CreateAction.Make().Modal().CreateAnother(false)];
```

The action checks `CanCreate`. Use the dedicated create page when the form needs file uploads or relationship repeaters.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/actions-create-modal-dark.png">
  <img src="images/panel/actions-create-modal.png" alt="A create action in a modal">
</picture>

[View ShowcaseTaskResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Actions/ShowcaseTaskResource.cs)
