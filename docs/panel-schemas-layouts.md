# Layouts

- [Grid](#grid)
- [Flex](#flex)
- [Fieldset](#fieldset)

Compose fields or entries with a responsive grid, a flexible row or a labeled fieldset.

<a name="grid"></a>

## Grid

```csharp
Grid.Make(2).Schema(TextInput.Make("Street"), TextInput.Make("City"))                                     // 2 columns, 1 on phones
Grid.Make(new { @default = 1, md = 2, xl = 3 }).Schema(TextInput.Make("Name"), TextInput.Make("Email"))  // responsive: default, sm, md, lg, xl, 2xl
```

`Columns(...)` takes the same int or responsive values on every layout (Section, Fieldset, Tab, Step).

<a name="flex"></a>

## Flex

Components side by side; each grows unless it calls `.Grow(false)`. Below `From` (md by default) they stack.

```csharp
Flex.Make(TextInput.Make("Price"), Toggle.Make("IsFeatured").Grow(false)).From("md").VerticallyAlignCenter()
```

<a name="fieldset"></a>

## Fieldset

```csharp
Fieldset.Make("Address").Schema(TextInput.Make("Street"), TextInput.Make("City"))   // 2 columns from lg
Fieldset.Make("Address").Contained(false)                                          // no border
```

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/schemas-tabs-dark.png">
  <img src="images/panel/schemas-tabs.png" alt="Schemas: Tabs, sections and wizards.">
</picture>

[View SchemaDemoResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Schemas/SchemaDemoResource.cs)
