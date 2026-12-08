# Text input

- [Options and behavior](#options-and-behavior)

Use a single-line input for a string, email address or scalar number. Choose the input type to match the value you expect.

Pass this field to `schema.Components(...)` in the resource’s `Form()` method.

```csharp
TextInput.Make("Email").Email().PrefixIcon("o-envelope").Placeholder("you@example.com");
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/field-email-dark.png">
  <img src="images/panel/field-email.png" width="412" alt="Email field rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
TextInput.Make("Email").Email();
TextInput.Make("Password").Password().Revealable();
TextInput.Make("Phone").Tel().Mask("(999) 999-9999");   // 9 = digit, a = letter, * = any
TextInput.Make("Website").Url();
TextInput.Make("Price").Numeric().Step(0.01m);
TextInput.Make("Quantity").Integer();
TextInput.Make("Country").Datalist("Indonesia", "Netherlands");
TextInput.Make("Code").Autocomplete("one-time-code").InputMode("numeric");
```

[View FormShowcaseResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs)
