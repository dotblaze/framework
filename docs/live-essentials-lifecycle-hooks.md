# Lifecycle Hooks

Use lifecycle methods for initialization, fresh queries, and property validation. They are not callable browser actions.

- [Request lifecycle](#request-lifecycle)
- [Validate a changed field](#validate-a-changed-field)
- [Initialization and hydration](#initialization-and-hydration)

<a name="request-lifecycle"></a>

## Request lifecycle

| Hook | Runs |
|---|---|
| `Boot()` | At the start of every request, including the first render. |
| `Mount()` | Once, on the first render, after the parameters are set. |
| `Hydrate()` | At the start of every later request, after the state is restored. |
| `Updating(property, value)` / `Updating{Property}(value)` | Before a property is changed from the browser. |
| `Updated(property)` / `Updated{Property}()` | After it is changed. |
| `Rendering()` | Before every render. |
| `Dehydrate()` | At the end of every request, before the state is saved. |

All hooks may be `async`. `Updated{Property}` and `Updating{Property}` are found by name and may take the new value as a parameter.

<a name="validate-a-changed-field"></a>

## Validate a changed field

```csharp
public class ContactForm : LiveComponent<ContactForm>
{
    public string Email { get; set; } = "";
    public override void Rules(RuleSet<ContactForm> rules) =>
        rules.Field(x => x.Email).NotEmpty().EmailAddress();
    public Task UpdatedEmail() => ValidateOnly(nameof(Email));
}
```

```html
@model ContactForm
<div>
    <label for="email">Email</label>
    <input id="email" live:model.blur="Email" />
    @if (Model.Error("Email") is string error)  <p role="alert">{{ error }}</p> @endif
</div>
```

Import `FluentValidation` for rule extensions. `UpdatedEmail` observes browser updates; assigning the property in an action does not synthesize an input event.

<a name="initialization-and-hydration"></a>

## Initialization and hydration

1. The first render runs `Boot` and `Mount`, renders the view, and adds `live:id`, `live:snapshot` (the state and some bookkeeping as JSON), and `live:checksum` (a signature made with the app's [Data Protection keys](encryption.md)) to the root element.
2. An action sends the snapshot, the checksum, the changed properties, and the calls to `POST /_live/update`, with the CSRF token in the `RequestVerificationToken` header. Independent components committing in the same browser turn are bundled into `POST /_live/batch` (up to 50 per batch).
3. The server checks the signature, restores the component (models are fetched again), applies the updates with their hooks, runs the actions, renders the view, and returns the HTML, a new snapshot, and the effects (events, redirect, download, and buffered stream frames). Computed caches belong to this restored instance only. Actions using `Stream()` can emit NDJSON frames before the final response; each such component uses its own update request.
4. live.js patches the DOM with morphdom, keeping the focused input and child components, and fires the events.

A request runs through the normal pipeline, so `Auth`, the database, and every facade work in components. Requests of one component are sent one at a time, in order. Each entry in a batch still verifies its own signature and persistent middleware, and returns its own status; a batch is not a transaction. Because the signature uses the Data Protection keys, every server must share them (see [deployment](deployment.md)).

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
