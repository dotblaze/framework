# Inertia with Vue and React

- [Installation](#installation)
- [Complete example: build a posts app](#complete-example)
- [Routes and authentication](#routing)
- [Controllers and page props](#controllers)
- [Shared data and layouts](#layouts)
- [Forms, validation and flash messages](#forms)
- [File uploads: import a text post](#uploads)
- [Partial reloads and asset versions](#visits)
- [Testing](#testing)
- [Troubleshooting](#troubleshooting)

The DotBlaze Inertia starters let you build a Vue or React page with server-side routes, session authentication and model policies. This guide starts with the generated post editor and adds a layout and a text file importer. The same edits work with both clients.

<a name="installation"></a>

## Installation

Use the .NET 10 SDK, Node.js with npm, SQLite and matching builds of the DotBlaze framework, [CLI and templates](cli.md#setup). Check `dotblaze --help` for the Inertia options and `dotnet new list dotblaze` for the application template. The code in this checkout targets Inertia v2. The [server adapter](../src/DotBlaze/Http/Inertia.cs) ships in DotBlaze. The client lockfile pins the JavaScript adapters.

Choose **one** command in a clean parent directory. The CLI needs an empty destination and accepts a single `--spa` option.

| Client | Command | Generated entry point |
|---|---|---|
| Vue 3 | `dotblaze new Notes --spa=inertia-vue` | [client/inertia-vue.js](../samples/Visits/inertia-vue.js) |
| React | `dotblaze new Notes --spa=inertia-react` | [client/inertia-react.js](../samples/Visits/inertia-react.js) |

The shorter options `--spa=vue` and `--spa=react` select the separate [DotBlaze Visit protocol](operations.md#spa-starters).

<a name="complete-example"></a>

## Complete example: build a posts app

After generating `Notes`, run these commands from its parent directory.

```shell
cd Notes
npm install
npm run build
npm --prefix client ci
npm --prefix client run build
dotblaze migrate
dotblaze serve
```

The root build prepares the Blade assets used by the account pages. The client build bundles the selected JavaScript entry into `wwwroot/build/` with esbuild. Repeat the client build after changing files under `client/`. The CLI creates a private `.env` with an application key. Keep the default SQLite connection for this walkthrough.

1. Open the server URL, go to `/register` and create an account. The template's log mailer prints the verification link in the application output. Follow that link in the same browser.
2. Open `/`. The Vue starter redirects to `/_visit/inertia-vue` and the React starter to `/_visit/inertia-react`. The page shows **Posts**, your email and an empty editor.
3. Select **Create** with empty fields. Expect **Enter a title and body.** Enter `First note` and `Pack the samples`, then select **Create** again. Expect **Post saved.** and one list item.
4. Select **Edit**. The URL gains `?edit=<id>`. Reload to reopen that post, change its title and select **Update**. Select **Delete** to remove it.
5. Follow your email link to the Blade profile page, return to posts and sign out.

To explore both clients in this repository, run `npm ci` and `npm run build` in [samples/Visits](../samples/Visits). Start a [configured SampleApp](../samples/SampleApp) in Development or Testing with migrations and frontend assets ready. Sign in with a verified account and open either client URL. The generated starter accepts only its chosen client.

<a name="routing"></a>

## Routes and authentication

The [generator](../src/DotBlaze.Cli/Spa.cs) registers the following routes in `routes/web.cs`. This excerpt from `Web.Map()` shows Vue. React changes the home redirect to `/_visit/inertia-react`. The routes are already registered in a generated project.

```csharp
Route.Redirect("/", "/_visit/inertia-vue").Name("home");
Route.Middleware("auth", "verified").Group(() =>
{
    Route.Get<VisitController>("/_visit/{client}", c => c.Index);
    Route.Post<VisitController>("/_visit/save", c => c.Save);
    Route.View("/profile", "profile");
});
```

The middleware checks the session and verified email. The controller restricts queries to the current user's ID, assigns ownership on creation and checks the update or delete policy for existing posts. Apply these checks to every new endpoint. A post ID, client name or hidden button cannot establish ownership.

Login, verification, profile and sign-out use Blade. Use a regular link for the profile and a CSRF-protected POST for logout. The [client helper](../samples/Visits/inertia.js) reloads the current URL when a visit receives an ordinary HTML response, allowing the browser to follow the login redirect after session expiry.

<a name="controllers"></a>

## Controllers and page props

Open `app/Http/Controllers/VisitController.cs`. The following excerpt from [Index](../samples/SampleApp/app/Http/Controllers/VisitController.cs) runs after the client check, authenticated query and script lookup. The controller projects each row to its ID, title and body.

```csharp
var rows = posts.Select(p => new { p.Id, p.Title, p.Body });
return Inertia.Page(HttpContext, "Posts", () => new
{
    client,
    posts = rows,
    user = new { user.Name, user.Email },
    status = TempData["visit.status"],
    errors = TempData["visit.error"] is string message
        ? new { post = message } : (object)new { }
}, script, script);
```

The first `script` argument is a local module URL. The second supplies its content-versioned URL as the page version. The props factory must return a JSON object. DotBlaze uses web JSON naming, so `user.Email` becomes `user.email`. Every prop can be read by the browser. Project only fields the user may see.

On the first GET, DotBlaze embeds the encoded page object in `<main id="app" data-page="…">`. Both entry points call `createInertiaApp` and resolve the exact component name `Posts`. Register any additional component in the selected entry point's resolver. Subsequent visits with `X-Inertia: true` receive JSON containing the component, props, URL, version and history flags. Page responses use `Cache-Control: private, no-store` and vary on `X-Inertia`.

<a name="layouts"></a>

## Shared data and layouts

The starter supplies `user` explicitly on each page. To share data across more controllers, build a common projection from the authenticated user on each request and include it in each props factory. Keep per-request data out of static fields.

Both clients pass `usePage().props` through `current` in `client/inertia.js`. It exposes the user as `client.page.shared` and the CSRF token as `client.page.token`. The [shared renderer](../samples/Visits/posts.js) receives Vue's `h` or React's `createElement`.

To add a common header, rename the existing `export function render(h, client)` in `client/posts.js` to `function posts(h, client)`, leaving its body intact. Append this replacement export.

```js
export function render(h, client) {
    return h('div', null,
        h('header', null, 'Notes for ' + client.page.shared.name),
        posts(h, client)
    );
}
```

Rebuild the client and refresh. Expect **Notes for** followed by the signed-in user's name above the editor. This wrapper renders inside the Inertia page. Blade account pages keep their own layout.

<a name="forms"></a>

## Forms, validation and flash messages

The editor sends JSON to `POST /_visit/save`. A new post needs a title and body. Updating adds `id`. Deleting sends the existing post with `delete: true`. The client includes its generated client name so the server can redirect to the correct page.

This excerpt from `editor` in `client/inertia.js` shows the visit options. The adapter adds the session's request token to `props.csrfToken`. Send it in the `RequestVerificationToken` header for writes.

```js
router.post('/_visit/save', { ...data, client: state.page.props.client }, {
    headers: { RequestVerificationToken: state.page.token },
    preserveState: 'errors',
    replace: true,
    onFinish() { state.busy = false; update(); }
});
```

The controller requires a nonblank title of at most 150 characters and a nonblank body of at most 5,000. On failure it stores a message under `TempData["visit.error"]`. On success it sets `TempData["visit.status"]`. Both paths use `Inertia.SeeOther(HttpContext, path)` to return a 303 redirect to a local GET. The next page exposes `errors.post` or `status`. The editor keeps its input on validation errors. Reloading after the message has been read clears it.

<a name="uploads"></a>

## File uploads: import a text post

This optional extension adds a separate multipart endpoint to the generated app. The existing `Save` action binds JSON. The importer reads a small text file in memory, then calls the existing save logic to create a post titled **Imported note**. It stores only the text. It never uses the supplied filename as a path.

**1. Register the route.** Add this line inside the existing `auth` and `verified` group in `routes/web.cs`.

```csharp
Route.Post<VisitController>("/_visit/import", c => c.Import);
```

**2. Add the action.** Insert this method inside `VisitController`. The generated web project imports `Microsoft.AspNetCore.Http` implicitly and the controller already imports `Microsoft.AspNetCore.Mvc`.

```csharp
[RequestSizeLimit(32_768)]
public async Task<IActionResult> Import([FromForm] string client, [FromForm] IFormFile? file)
{
    if (Request.Headers["X-Inertia"] != "true" || !Supported(client))
        return BadRequest();

    if (file is { Length: > 0 and <= 16_384 } &&
        Path.GetExtension(file.FileName).Equals(".txt", StringComparison.OrdinalIgnoreCase))
    {
        using var reader = new StreamReader(file.OpenReadStream(),
            new System.Text.UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: false);
        try
        {
            var body = await reader.ReadToEndAsync(HttpContext.RequestAborted);
            return await Save(new Edit(null, "Imported note", body, Client: client));
        }
        catch (System.Text.DecoderFallbackException)
        {
            // Show the same validation message as other unsupported files.
        }
    }

    TempData["visit.error"] = "Choose a UTF-8 .txt file up to 16 KiB.";
    return Inertia.SeeOther(HttpContext, $"{Request.PathBase}/_visit/{client}");
}
```

**3. Send multipart data.** Add this method inside the `state` object in `editor` in `client/inertia.js`, just before `save(data)`.

```js
upload(file) {
    if (!file || state.busy) return;
    const form = new FormData();
    form.append('client', state.page.props.client);
    form.append('file', file);
    state.busy = true;
    update();
    router.post('/_visit/import', form, {
        headers: { RequestVerificationToken: state.page.token },
        preserveState: 'errors',
        replace: true,
        onFinish() { state.busy = false; update(); }
    });
},
```

**4. Add a picker.** In `client/posts.js`, insert the following expression immediately after the `h('h1', null, 'Posts'),` line in the post renderer. The picker also works without the optional layout.

```js
h('label', null, 'Import text', h('input', {
    type: 'file', accept: '.txt', disabled: client.busy,
    onChange: event => {
        const input = event.target;
        const file = input.files[0];
        input.value = '';
        client.upload(file);
    }
})),
```

**5. Try it.** Stop the server, run `npm --prefix client run build` and restart with `dotblaze serve`. Select a UTF-8 file named `note.txt` containing `Pack the samples`. Expect **Post saved.** Select **Edit** on **Imported note** to see the text. An empty file shows the file validation message. The existing body length limit still applies. A request over 32 KiB may be rejected by the server before the action runs.

<a name="visits"></a>

## Partial reloads and asset versions

To refresh just the posts, call `router.reload({ only: ['posts'] })` from the selected entry module, which already imports `router`. The server applies the selection only when the partial component matches `Posts`.

| Request | Response |
|---|---|
| `X-Inertia-Partial-Data: posts,user` and `X-Inertia-Partial-Except: user` for `Posts` | Returns posts, errors and a fresh request token. Exclusions take precedence. |
| Partial request for another component | Returns the full props object. |
| GET with an outdated `X-Inertia-Version` | Returns 409 and `X-Inertia-Location` with the current path and query. The client reloads the page. |

Partial reloads filter top-level keys **after** the props factory runs. They reduce response size but still run the controller query. The version check runs before the factory, preserving unread flash data for the reload. The starter renders JavaScript in the browser and has no server-side JavaScript renderer or deferred prop scheduler.

<a name="testing"></a>

## Testing

The layout and upload examples were applied to separate generated Vue and React projects and checked in Chromium. Both builds passed. The browser showed the signed-in name, rejected an empty file and displayed the imported title and body when editing the new post.

Run the [HTTP tests](../tests/SampleApp.Tests/InertiaTest.cs) from the framework repository root.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~InertiaTest
```

The tests cover both adapters, initial HTML, CSRF rejection, validation redirects, partial props, version conflicts and rejection of external paths. The [browser test](../tests/Browser/spa.e2e.js) exercises account verification, CRUD, browser history and session expiry in generated projects. The [CI workflow](../.github/workflows/ci.yml) shows the isolated SQLite database, testing environment, server log and Playwright setup. The optional layout and upload changes are outside the generated starter.

<a name="troubleshooting"></a>

## Troubleshooting

- **The CLI rejects the option.** Check the installed CLI and template versions. Use an empty destination and omit other template options.
- **The page is blank.** Check the script request under `/build/`, rerun the client build and confirm that the resolver includes the server's component name.
- **A write returns 400.** Check the current CSRF token, the selected client and the request encoding. Use JSON for save and multipart for import.
- **The page loads the login form.** Sign in again and verify the account. Check that the session cookie belongs to the same origin.
- **A reload repeatedly returns 409.** Ensure all application instances serve the same build and preserve the Inertia request and response headers.
