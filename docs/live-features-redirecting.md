# Redirecting

Send the user to a new page after a successful action and optionally flash a message.

- [Usage](#usage)

<a name="usage"></a>

## Usage

```csharp
Flash("status", "Post created.");
RedirectRoute("posts.show", new { post = post.Id });   // or Redirect("/posts")
```

The browser navigates after the response. `Flash` stores [flash data](responses.md#flash-data) for the next page. `SkipRender()` updates the state without sending new HTML.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
