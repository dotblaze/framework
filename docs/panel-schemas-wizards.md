# Wizards

Organize a multi-step form into a fixed sequence of steps.

```csharp
Wizard.Make(
    Step.Make("Account").Description("Who you are").Icon("heroicon-o-user").Schema(TextInput.Make("Name").Required()),
    Step.Make("Billing").Schema(TextInput.Make("BillingEmail").Email().Required()))
    .StartOnStep(1)
    .Skippable()                    // the header links to any step
    .SubmitAction("Create account") // submit button on the last step; hides the form's own buttons
    .NextActionLabel("Continue").PreviousActionLabel("Back")
```

In a panel resource form, **Next** calls `ValidateWizardStep(wizard, step)` on the live component: only the visible,
enabled fields of that step are validated; when they pass, the browser shows the next step. Save still validates all
steps and opens the first step with errors. Elsewhere (action modals) Next checks the browser's own field validity.
Give a wizard a `.Key("...")` when a form has more than one.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/schemas-wizard-dark.png">
  <img src="images/panel/schemas-wizard.png" alt="A wizard with a step header">
</picture>

[View SchemaDemoResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Schemas/SchemaDemoResource.cs)
