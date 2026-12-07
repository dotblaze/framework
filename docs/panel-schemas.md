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

```csharp
Grid.Make(2).Schema(...)                                     // 2 columns, 1 on phones
Grid.Make(new { @default = 1, md = 2, xl = 3 }).Schema(...)  // responsive: default, sm, md, lg, xl, 2xl
```

`Columns(...)` takes the same int or responsive values on every layout (Section, Fieldset, Tab, Step).

## Flex

Components side by side; each grows unless it calls `.Grow(false)`. Below `From` (md by default) they stack.

```csharp
Flex.Make(TextInput.Make("Price"), Toggle.Make("IsFeatured").Grow(false)).From("md").VerticallyAlignCenter()
```

## Fieldset

```csharp
Fieldset.Make("Address").Schema(TextInput.Make("Street"), TextInput.Make("City"))   // 2 columns from lg
Fieldset.Make("Address").Contained(false)                                          // no border
```

## Section

```csharp
Section.Make("Profile")
    .Description("Shown on your public page.")
    .Icon("heroicon-o-user")
    .HeaderActions(Text.Make("Required").Badge().Color("warning"))  // header slot: any components
    .FooterActions(Text.Make("Last saved 2 minutes ago"))
    .Aside()            // heading on the left, card on the right
    .Collapsible()      // or .Collapsed() to start closed
    .Compact()          // smaller paddings
    .Secondary()        // gray card
    .Contained(false)   // no card
    .Columns(2)
    .Schema(...)
```

The collapsed state is kept in the browser and survives live updates (validation, live fields).

## Tabs

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/schemas-tabs-dark.png">
  <img src="images/panel/schemas-tabs.png" alt="Tabs with icons and a badge inside a form">
</picture>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/schemas-tab-details-dark.png">
  <img src="images/panel/schemas-tab-details.png" alt="The Details tab with a fieldset and collapsible sections">
</picture>

```csharp
Tabs.Make("Settings",
    Tab.Make("General").Icon("heroicon-o-cog-6-tooth").Schema(...),
    Tab.Make("Notifications").Badge(3, "danger").Schema(...))
    .ActiveTab(2)                    // counted from 1
    .PersistTabInQueryString()       // ?tab=notifications
    .Vertical()                      // tab list on the left
    .Contained(false)                // tab list as a floating pill bar
```

Tabs are ARIA tabs (arrow keys, Home/End). All tabs stay in the form, so saving validates every field; tabs with
errors are marked, and the first one opens.

## Wizard

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/schemas-wizard-dark.png">
  <img src="images/panel/schemas-wizard.png" alt="A wizard with a step header">
</picture>

```csharp
Wizard.Make(
    Step.Make("Account").Description("Who you are").Icon("heroicon-o-user").Schema(...),
    Step.Make("Billing").Schema(...))
    .StartOnStep(1)
    .Skippable()                    // the header links to any step
    .SubmitAction("Create account") // submit button on the last step; hides the form's own buttons
    .NextActionLabel("Continue").PreviousActionLabel("Back")
```

In a panel resource form, **Next** calls `ValidateWizardStep(wizard, step)` on the live component: only the visible,
enabled fields of that step are validated; when they pass, the browser shows the next step. Save still validates all
steps and opens the first step with errors. Elsewhere (action modals) Next checks the browser's own field validity.
Give a wizard a `.Key("...")` when a form has more than one.

## Callout

```csharp
Callout.Make("Payment overdue").Description("Pay before Friday to keep access.").Danger()   // Info, Success, Warning, Danger
Callout.Make("Note").Color("primary").Icon("heroicon-o-light-bulb").Footer(Text.Make("Learn more"))
```

## Empty state

```csharp
EmptyState.Make("No invoices yet").Description("They appear once billed.").Icon("heroicon-o-document").Footer(...)
```

## Prime components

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

## Custom views and components

`View.Make("/Views/Panel/Promo.cshtml", data)` renders your own Razor view; its model is the panel's
`ComponentView` (`Model.Component`, `Model.Schema.Record`, `Model.Schema.Values`, `Model.Component.ViewDataValues`).

A custom component subclasses `DotBlaze.Schemas.Component` and either sets its view in the constructor or adds
`/Views/Panel/Components/{TypeName}.cshtml` to your app (found by type name, then base types):

```csharp
public sealed class RatingStars : DotBlaze.Schemas.Component
{
    public int Stars { get; private set; } = 4;
    RatingStars() { this.View("/resources/views/panel/rating-stars.cshtml"); }
    public static RatingStars Make(int stars = 4) => new() { Stars = stars };
}
```

```cshtml
@model DotBlaze.Panel.ComponentView
@{ var rating = (RatingStars)Model.Component; }
<div>@for (var i = 1; i <= 5; i++) { @DotBlaze.Panel.PanelIcons.Svg(i <= rating.Stars ? "s-star" : "o-star") }</div>
```

Layouts render their children with `PanelViews.Schema(Html, Model.Children(children, columns))`; use
`SchemaViews.GridStart(columns)` for the grid markup. See `samples/SampleApp/app/Panel/Resources/Showcase/Schemas`.

Colors are palette names (`primary`, `gray`, `success`, `danger`, `warning`, `info` or any registered with
`Panel.Colors(...)`); components use the `.fi-color-{name}` class. Dark mode styles use `:where(.dark)`.
