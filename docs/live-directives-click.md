# live:click

Call a public C# action when a button is clicked. Use this directive inside a Live component with `Live.Scripts()` in the page layout. DotBlaze uses `live:`, not `wire:`.

- [Usage and behavior](#usage-and-behavior)
- [Magic actions](#magic-actions)
- [Secure action arguments](#secure-action-arguments)

<a name="usage-and-behavior"></a>

## Usage and behavior

Public methods are actions. They may be `async` and take parameters:

```csharp
public void GoToPage(int page) => Page = Math.Max(1, page);

public async Task Delete(long id)
{
    var post = await Post.FindOrFail(id);
    await Gate.Authorize("delete", post);
    await post.Delete();
}
```

```html
<button type="button" live:click="GoToPage({{ Model.Page + 1 }})">Older</button>
<button type="button" live:click="Delete({{ post.Id }})">Delete</button>
<form live:submit="Save">...</form>
<input live:keydown.enter="Search" />
```

| Directive | Fires on |
|---|---|
| `live:click` | click (`.prevent`, `.stop`, `.self` modifiers) |
| `live:dblclick` | double click |
| `live:submit` | form submit (the default submit is always prevented; the form's buttons are disabled until the response) |
| `live:keydown` | key press; `.enter`, `.escape`, `.tab`, `.space`, arrows, or a key name |

Arguments are JavaScript expressions evaluated in the browser (`$event` is the DOM event) and converted to the parameter types on the server.

<a name="magic-actions"></a>

## Magic actions

| Action | Effect |
|---|---|
| `$refresh` | Re-render without calling anything. |
| `$set('Name', value)` | Set a property and re-render. |
| `$toggle('Name')` | Flip a boolean property. |
| `$dispatch('event', data)` | Dispatch an [event](live.md#events) from the browser. |

<a name="secure-action-arguments"></a>

## Secure action arguments

Treat every action like a controller action: anyone can call it with any arguments. Authorize inside the action (`Gate.Authorize`, see [authorization](authorization.md)); an `AuthorizationException` answers `403`, a missing model `404`. Only public methods declared on your component are callable: lifecycle hooks, `Updating*`/`Updated*` hooks, and the base class's members (`Redirect`, `Dispatch`, ...) are not. Each request must carry the CSRF token, and a snapshot that was changed in the browser is refused with `403`.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)

## SampleApp screenshot

SampleApp counter after Increment. This illustrates the rendered component, not every snippet on this page.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/live/counter-dark.png">
  <img src="images/live/counter.png" width="688" alt="SampleApp counter after Increment">
</picture>
