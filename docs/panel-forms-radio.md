# Radio

- [Options and behavior](#options-and-behavior)

Display all choices when the reader must pick one value. A description can explain the difference between plans.

Pass this field to `schema.Components(...)` in the resource’s `Form()` method.

```csharp
Radio.Make("Plan").Options(new Dictionary<string, string> { ["free"] = "Free", ["pro"] = "Pro", ["enterprise"] = "Enterprise" })
    .Descriptions(new Dictionary<string, string> { ["free"] = "For side projects.", ["pro"] = "For growing teams.", ["enterprise"] = "Custom contracts." });
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/field-plan-dark.png">
  <img src="images/panel/field-plan.png" width="412" alt="Plan field rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
var plans = new Dictionary<string, string> { ["free"] = "Free", ["pro"] = "Pro" };
var descriptions = new Dictionary<string, string> { ["pro"] = "For growing teams." };

Radio.Make("Plan").Options(plans).Descriptions(descriptions).Inline();
Radio.Make("Confirmed").Boolean();     // Yes / No
```

[View FormShowcaseResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs)
