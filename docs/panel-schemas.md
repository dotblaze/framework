# Panel schemas: layouts and prime components

Forms (create/edit pages, action modals) and infolists (view pages) are both **schemas**: a tree of components.
Fields and entries hold state; **layout components** arrange them, and **prime components** show static content.
Layouts never change state paths: a field inside tabs, a wizard step or a section is still saved under its own name.

```csharp
using DotBlaze.Schemas;              // ColumnSpan, ColumnSpanFull, Grow, VisibleWhen ...
using DotBlaze.Schemas.Components;   // Section, Grid, Tabs, Wizard, Callout, Text ...

public override Schema Form(Schema schema) => schema.Components(
    Section.Make("Profile").Schema(TextInput.Make("Name"), TextInput.Make("Email")).Columns(2));
```

Layout components span the full row by default; give them `.ColumnSpan(n)` to place several side by side.
Every component accepts `.ColumnSpan`, `.ColumnStart`, `.ExtraClasses`, `.ExtraAttributes`, `.Key`, `.Hidden()`,
`.VisibleWhen(state => ...)`/`.HiddenWhen(...)` (state = form values; on view pages, the record's scalar properties).

## Grid

Compose fields or entries with a responsive grid, a flexible row or a labeled fieldset. [Read the layouts guide](panel-schemas-layouts.md).

## Flex

Compose fields or entries with a responsive grid, a flexible row or a labeled fieldset. [Read the layouts guide](panel-schemas-layouts.md).

## Fieldset

Compose fields or entries with a responsive grid, a flexible row or a labeled fieldset. [Read the layouts guide](panel-schemas-layouts.md).

## Section

Group related fields under a heading. Choose collapsible sections for optional detail. [Read the sections guide](panel-schemas-sections.md).

## Tabs

Split a long schema into labeled panels while retaining one form and one set of field names. [Read the tabs guide](panel-schemas-tabs.md).

## Wizard

Organize a multi-step form into a fixed sequence of steps. [Read the wizards guide](panel-schemas-wizards.md).

## Callout

Place an explanation or status message beside the fields it concerns. [Read the callouts guide](panel-schemas-callouts.md).

## Empty state

Show an empty-state component where a schema has no content to display. [Read the empty states guide](panel-schemas-empty-states.md).

## Prime components

Add display-only content to a schema alongside interactive fields. [Read the prime components guide](panel-schemas-prime-components.md).

## Custom views and components

Use a view-backed component when the layout needs custom markup. [Read the custom components guide](panel-schemas-custom-components.md).
