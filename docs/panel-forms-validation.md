# Validation

Define the rules on the same fields used by create and edit pages.

Rules run on the server when the form is saved. A live field also checks its sync rules each time it updates. `Required` runs first, and the other rules are skipped when the value is empty.

```csharp
TextInput.Make("Email").Email().Required().Unique<User>(ignoreRecord: true);
TextInput.Make("Website").Url();
TextInput.Make("Sku").Regex("^[A-Z]{3}-[0-9]{3}$");
TextInput.Make("Handle").AlphaDash().MinLength(3).MaxLength(30);   // or .Length(8)
TextInput.Make("Price").Numeric().MinValue(0).MaxValue(1000);
TextInput.Make("Age").Integer();
Select.Make("Size").In("s", "m", "l");                              // .NotIn(...)
TextInput.Make("Password").Password().Confirmed();                  // compares PasswordConfirmation
TextInput.Make("Repeat").Same("Password");                          // .Different("OldPassword")
TextInput.Make("Company").RequiredIf("Type", "business");           // RequiredUnless, RequiredWith, RequiredWithout
DatePicker.Make("EndsOn").After("StartsOn");                        // Before, BeforeOrEqual, AfterOrEqual; "today", "tomorrow", "now", "2026-01-31"
Select.Make("AuthorId").Exists<User>("id");
```

`Unique<TModel>(column, ignoreRecord)` and `Exists<TModel>(column)` query the database. They run asynchronously when the form is saved or a modal action is confirmed. When `ignoreRecord` is true, the edit page ignores the record that is being edited.

Custom rules and messages:

```csharp
TextInput.Make("Code")
    .Rule((value, state) => int.TryParse(value, out var n) && n % 2 == 0 ? null : "The code must be even.")
    .Rule(async (value, state) => await Codes.IsFree(value) ? null : "That code is taken.")   // async: runs on save
    .ValidationMessages(new Dictionary<string, string> { ["required"] = "We need a :attribute.", ["regex"] = "Use ABC-123." })
    .ValidationAttribute("product code");
```

Messages are keyed by rule name (`required`, `email`, `regex`, `unique`, `min`, `max`, ...). `:attribute` is replaced with the validation attribute, which defaults to the label.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/forms-validation-dark.png">
  <img src="images/panel/forms-validation.png" alt="Inline validation errors and the error banner">
</picture>

[View FormShowcaseResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs)
