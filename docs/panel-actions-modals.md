# Modals

Use a modal to keep the reader on the current page while they inspect a record, enter action data or confirm a change.

A form modal (the data is validated with the fields' rules before the handler runs):

```csharp
Action.Make("retitle")
    .Schema(TextInput.Make("Title").Required().MaxLength(255))
    .FillForm(record => new Dictionary<string, string> { ["Title"] = ((Post)record!).Title })
    .Action(async (record, data) => { var post = (Post)record!; post.Title = data["Title"]; await post.Save(); });
```

Modal options:

```csharp
.ModalHeading("Change the title").ModalDescription("The old title is kept in the history.")
.ModalIcon("heroicon-o-pencil", "warning")
.ModalWidth("lg")                    // xs, sm, md, lg, xl, 2xl … 7xl, screen (default: md for confirmations, 4xl for forms)
.SlideOver()                         // full-height panel from the right
.ModalSubmitActionLabel("Save").ModalCancelActionLabel("Close")
.ModalFooterActionsAlignment("end")  // start (forms), center (confirmations), end
.CloseModalByClickingAway(false)
.ModalContent("/Views/Posts/Preview.blade.html")       // model: ActionModalView (Action, Record, Component, Page)
.ModalContentFooter("/Views/Posts/Hint.blade.html")
.ModalSubmitAction(false)                          // only a cancel button
.ModalHidden()                                     // run right away
```

Confirmation modals show the icon in a colored circle, the heading ("Delete post") and "Are you sure you would like to do
this?", with **Cancel** and **Confirm** buttons. Modals are `<dialog>` elements labelled by their heading: focus stays inside,
Esc closes them, and clicking the backdrop closes them unless disabled.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/slide-over-dark.png">
  <img src="images/panel/slide-over.png" alt="Slide-over: Action forms in a modal or a slide-over.">
</picture>

[View ShowcaseTaskResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Actions/ShowcaseTaskResource.cs)
