# DotBlaze.UI

- [Scope and Setup](#setup)
- [Components](#components)
    - [Avatar](#avatar)
    - [Button](#button)
    - [Field](#field)
    - [Input](#input)
    - [Textarea](#textarea)
    - [Select](#select)
    - [Checkbox](#checkbox)
- [Regenerating Screenshots](#screenshots)
- [Labels and Validation](#validation)
- [Live Buttons](#buttons)
- [Styling](#styling)
- [Complete Example](#complete-example)
- [Verification](#verification)

<a name="setup"></a>

## Scope and Setup

`DotBlaze.UI` is an **optional NuGet package** containing a component catalog and project-local installation commands. Live stays in core. Without a reference to `DotBlaze.UI`, `dotblaze ui` is unknown and does not appear in `dotblaze list`. After installing/restoring the package and rebuilding, DotBlaze discovers its command automatically. Removing the package and rebuilding removes the command again; previously copied components remain your application's files.

Run from the application's project directory:

```sh
dotnet add package DotBlaze.UI
dotblaze ui
dotblaze ui component install
dotblaze ui component list
dotblaze ui component add avatar
dotblaze ui component add button
npm run build
```

Without the global CLI, use `dotnet run -- ui component install` and `dotnet run -- ui component add avatar`. The `dotblaze ui` family delegates to the current app, not a globally installed UI catalog. `dotblaze ui component` also shows component help. All component operations use the `component` group; the older `ui install`, `ui list`, and `ui add` forms are no longer accepted. The `layout` and `theme` command groups are not implemented yet.

| Command | Behavior |
|---|---|
| `dotblaze ui` | Show help and setup instructions; no files are written. |
| `dotblaze ui component install` | Publish shared `resources/css/ui.css` and add its import to `resources/css/app.css`. Safe to repeat; existing CSS is preserved and imports are not duplicated. |
| `dotblaze ui component list` | List the components bundled in the installed version; no network requests or writes. |
| `dotblaze ui component add <name>` | Copy the selected component into `resources/views/components/ui/<name>.blade.html`. Requires installation first. Existing components are skipped, never silently overwritten. |

Templates and CSS ship inside the NuGet package; adding a component does not fetch files from a remote registry. The initial catalog has avatar, button, field, input, textarea, select, and checkbox. The kit has no JavaScript runtime, icon pack, or npm dependency of its own: its current controls use native HTML/CSS, while [Live](live.md) handles interactive requests. Installing unused libraries is unnecessary. Modal, dropdown, date picker, and custom select widgets are not in this initial catalog.

Enable the existing [component tag helper](views.md#enabling-components) in `_ViewImports.cshtml`. The standard app already has `@addTagHelper *, DotBlaze` and `@using DotBlaze`. For Live forms, include `{{ Live.Scripts() }}` in the layout; ordinary HTML forms need no Live script. The installer does not rewrite your layout or npm configuration. With the standard Tailwind setup, views under `resources/views` are already scanned and UI uses plain CSS class names. Custom build setups must include the published stylesheet themselves.

Both Blade and Razor views can use `<x-ui.*>` tags. In Razor callers, replace Blade `{{ expression }}` attribute values with `@expression`. Components are copied source, not automatically updated runtime views: upgrading the package updates the catalog, **not your customized files**. Review and merge new templates/styles deliberately when upgrading.

<a name="components"></a>

## Components

| Component | Behavior |
|---|---|
| `<x-ui.avatar src="/avatar.jpg" alt="Profile photo" />` | Image avatar; omit `src` and set `initials="AB"` for a text fallback. Give informative avatars `alt`; empty alt means decorative. |
| `<x-ui.field for="id" label="Name">` | Required `for` matches its control's `id`. Optional `description` and `error` render associated text. Its slot holds one control. Other attributes belong to the field wrapper. |
| `<x-ui.input />` | Native input, defaults to `type="text"`. Pass `type="email"`, `name`, `value`, `required`, etc. |
| `<x-ui.textarea>Text</x-ui.textarea>` | Native textarea, defaults to four rows. Initial text is the slot, not a `value` attribute. |
| `<x-ui.select>…</x-ui.select>` | Native select. Supply option elements in the slot; use `selected` for server-rendered defaults. |
| `<x-ui.checkbox />` | Native checkbox. Supply a label through a field or an external `<label for>`. Pass `checked` for its initial state. |
| `<x-ui.button>Save</x-ui.button>` | Native button, defaults to `type="button"`. Variants: `primary` (default), `secondary` (outlined), `filled`, `ghost`, `danger`. Unknown variants fall back to primary. Sizes: default (40px), `size="sm"` (32px), `size="xs"` (24px). |

Controls forward `live:*`, `aria-*`, `data-*`, `id`, `name`, and other attributes to the actual control, not a wrapper. Caller classes are appended to the kit class. Boolean expressions behave like native Razor attributes: false/null omit an attribute and true emits it. A literal `disabled="false"` is still a **disabled HTML control**; use a boolean expression instead. Minimized `disabled` and `checked` are supported.

Text and attribute values are HTML-encoded. Slots accept markup, so do not place untrusted strings into raw/unescaped output.

The screenshots below are generated from the actual sample Blade components in light and dark themes, not mockups. Each `<picture>` selects the dark image when the browser reports `prefers-color-scheme: dark`, and otherwise uses the light image. No JavaScript is needed. Documentation renderers must preserve `<picture>` / `<source>` for automatic switching; a site-only theme toggle that does not change this media preference will need site-specific integration. Run `dotblaze ui component install` once before adding components, then rebuild CSS/views after installation.

<a name="avatar"></a>

### Avatar

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/ui/avatar-dark.png">
  <img src="images/ui/avatar.png" alt="Avatar: initials in three sizes">
</picture>

```sh
dotblaze ui component add avatar
```

```html
<x-ui.avatar initials="AB" alt="Alex Brown" />
<x-ui.avatar initials="CD" alt="Casey Davis" style="--ui-avatar-size: 3.5rem" />
<x-ui.avatar initials="EF" alt="Ellis Ford" style="--ui-avatar-size: 4.5rem" />
```

For a photo, pass `src="/images/profile.jpg"` and appropriate `alt` text. Initials are used when `src` is absent; they are not an automatic fallback for an image URL that fails to load. Use empty `alt` for a decorative avatar next to the person's name.

<a name="button"></a>

### Button

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/ui/button-dark.png">
  <img src="images/ui/button.png" alt="Button variants: primary, secondary, filled, ghost, danger, and disabled">
</picture>

```sh
dotblaze ui component add button
```

```html
<x-ui.button>Save changes</x-ui.button>
<x-ui.button variant="secondary">Cancel</x-ui.button>
<x-ui.button variant="filled">Filled</x-ui.button>
<x-ui.button variant="ghost">Ghost</x-ui.button>
<x-ui.button variant="danger">Delete</x-ui.button>
<x-ui.button disabled>Disabled</x-ui.button>
```

Use `primary` sparingly, typically for a form's main submit action. `secondary` is the outlined neutral button for most other actions, `filled` is a quieter tinted button, and `ghost` has no background until hovered (toolbars, inline actions). For compact layouts pass `size="sm"` or `size="xs"`:

```html
<x-ui.button size="sm" variant="secondary">Edit</x-ui.button>
<x-ui.button size="xs" variant="ghost">Copy</x-ui.button>
```

Buttons default to `type="button"`; use `type="submit"` inside a form. See [Live Buttons](#buttons) for loading text and action bindings.

<a name="field"></a>

### Field

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/ui/field-dark.png">
  <img src="images/ui/field.png" alt="Field with an associated label, description, and validation error">
</picture>

```sh
dotblaze ui component add field
dotblaze ui component add input
```

```html
<x-ui.field for="profile-name" label="Display name"
            description="Visible on your public profile."
            error="Please enter your name.">
    <x-ui.input id="profile-name" placeholder="Your name"
                aria-invalid="true"
                aria-describedby="profile-name-description profile-name-error" />
</x-ui.field>
```

The field is a wrapper, not an input. Install the control used in its slot separately. The static error above demonstrates its appearance; real forms should pass the current validation error as shown in [Labels and Validation](#validation).

<a name="input"></a>

### Input

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/ui/input-dark.png">
  <img src="images/ui/input.png" alt="Email input with an associated label and placeholder">
</picture>

```sh
dotblaze ui component add input
```

```html
<label for="email">Email address</label>
<x-ui.input id="email" name="Email" type="email" placeholder="you@example.com" />
```

Use a visible label, not only a placeholder. Native attributes such as `required`, `autocomplete`, `disabled`, and `maxlength` are forwarded to the input.

<a name="textarea"></a>

### Textarea

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/ui/textarea-dark.png">
  <img src="images/ui/textarea.png" alt="Textarea containing an example biography">
</picture>

```sh
dotblaze ui component add textarea
```

```html
<label for="bio">Biography</label>
<x-ui.textarea id="bio" name="Bio" rows="3"
               placeholder="Tell us a little about yourself.">I enjoy building useful things.</x-ui.textarea>
```

Initial content belongs in the slot, not a `value` attribute. For Live, add `live:model="Bio"`.

<a name="select"></a>

### Select

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/ui/select-dark.png">
  <img src="images/ui/select.png" alt="Native select showing the Public visibility option">
</picture>

```sh
dotblaze ui component add select
```

```html
<label for="visibility">Profile visibility</label>
<x-ui.select id="visibility" name="Visibility">
    <option value="public">Public — visible to everyone</option>
    <option value="private">Private — only you</option>
</x-ui.select>
```

This is a native select, not a JavaScript dropdown. The kit replaces only the closed control's arrow with its own chevron (the native arrow returns in forced-colors/high-contrast mode). The closed control is pictured; the expanded option menu follows the browser/operating system. Use `selected` for a server-rendered default or `live:model` for Live binding.

<a name="checkbox"></a>

### Checkbox

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/ui/checkbox-dark.png">
  <img src="images/ui/checkbox.png" alt="Checkboxes showing checked, unchecked, and disabled states">
</picture>

```sh
dotblaze ui component add checkbox
```

```html
<label><x-ui.checkbox name="EmailNotifications" checked /> Email notifications</label>
<label><x-ui.checkbox name="ProductUpdates" /> Product updates</label>
<label><x-ui.checkbox disabled /> Unavailable option</label>
```

The checkbox is still a native `<input type="checkbox">` (keyboard, form submission, and `live:model` are unchanged); only its box and check mark are drawn by CSS using the accent color. In forced-colors/high-contrast mode the browser's native checkbox is used.

The wrapping label supplies an accessible name and a larger click target. You can instead use an explicit `id` and `<label for="...">`. The screenshots include demo spacing; add your own layout classes when placing components together.

<a name="screenshots"></a>

## Regenerating Screenshots

From the repository root, install the sample build tools and browser dependencies once:

```sh
npm --prefix samples/SampleApp install
npm --prefix tests/Browser install
cd tests/Browser
npx playwright install chromium
cd ../..
```

Then regenerate all fourteen images (seven components × two themes):

```sh
npm --prefix tests/Browser run screenshots:ui
```

The [script](../tests/Browser/ui.screenshots.js) builds the sample CSS and .NET app, migrates an isolated temporary SQLite database, starts the sample on an available loopback port, and captures each `[data-ui-preview]` section from `/ui`. It stops the server in cleanup. It does not migrate or write the application's normal database/storage. Temporary run files and logs remain under the printed system-temp path for troubleshooting.

Images are written to `docs/images/ui/<component>.png` (light fallback) and `<component>-dark.png`, overwriting previously generated images. The script captures both browser color schemes and applies the matching `.dark` class to the sample; preview cards and native controls use the same theme. Dark defaults use neutral zinc (`#18181b`). The sample bundles the Inter variable font (copied from `@fontsource-variable/inter` by `npm run build`), so screenshots do not depend on the operating system's default sans-serif font. Areas outside the rounded cards are transparent, and the script checks the PNG corner alpha values so no white corners are baked into either theme. The viewport, locale, and device scale are fixed; animations are disabled and fonts/images are awaited. Browser text-rendering differences between operating systems may still affect individual pixels. The script checks that the expected components rendered, UI CSS loaded with matching card/background colors, and no browser errors occurred. It also loads the actual `<picture>` snippets from this document and verifies that all seven selected images switch dark → light → dark without a page reload.

To reuse an already running SampleApp, set `BASE_URL` to its origin before running the command. In this mode the script does **not** build, migrate, or stop that server; ensure its assets are current. When updating a component, regenerate and review its screenshot alongside the documentation changes.

<a name="validation"></a>

## Labels and Validation

Fields deliberately do not rewrite their child markup. Supply the same stable, page-unique id in `for` and on the control, and explicitly associate descriptions and errors:

```html
{{-- Inside a Live view whose model has DisplayName and validation rules. --}}
<x-ui.field for="profile-name" label="Name"
            description="Your public name." error="{{ Model.Error("DisplayName") }}">
    <x-ui.input id="profile-name" name="DisplayName" live:model.blur="DisplayName"
                value="{{ Model.DisplayName }}"
                aria-invalid="{{ Model.Error("DisplayName") is null ? "false" : "true" }}"
                aria-describedby="{{ Model.Error("DisplayName") is null ? "profile-name-description" : "profile-name-description profile-name-error" }}" />
</x-ui.field>
```

A description has id `{for}-description`; an error has id `{for}-error` and `role="alert"`. Only reference an error id when that error exists. With no description or error, omit `aria-describedby`. Pass lowercase strings `"true"` / `"false"` for ARIA state values, not C# booleans (which follow HTML boolean-attribute rules).

Validation still belongs to the Live component or request validator. The UI kit does not validate, persist data, sanitize server input, or replace authorization/CSRF protection. `required` and `maxlength` provide browser hints, not a server trust boundary. An unchecked native checkbox is omitted from an ordinary form POST; Live handles boolean binding directly.

<a name="buttons"></a>

## Live Buttons

```html
<form live:submit="Save">
    {{-- Fields go here. --}}
    <x-ui.button type="submit" loading="Saving…" live:target="Save">Save</x-ui.button>
</form>
```

`loading` is optional text shown during a matching Live request, using the existing `live:loading.inline` directive and a status region. `live:target` applies to both the regular and loading labels. Without a target, any request on the owning Live component shows loading. Live automatically disables form buttons while submitting, preserving buttons that were already disabled. Browsers can move focus away from a disabled submit button; this kit does not restore button focus after submission. Text-control focus is preserved across the tested validation updates.

For a standalone action, request disabling explicitly:

```html
<x-ui.button live:click="Save" live:target="Save"
             live:loading.attr="disabled" loading="Saving…">Save</x-ui.button>
```

Keep a permanently disabled action as a plain `disabled` button without a loading attribute directive. Loading behavior requires a containing Live component and Live scripts. Ordinary form buttons should omit `loading` and set `type="submit"`; remember `@csrf` on POST forms. The existing SampleApp post form demonstrates ordinary POST fallback alongside Live submission.

<a name="styling"></a>

## Styling

The default look is a neutral zinc palette: 40px controls, 14px text, 8px radius, light borders with a slightly stronger bottom edge and a subtle shadow, and a dark primary button (white in dark mode). The kit inherits your page font; it looks best with a modern sans-serif such as Inter, which the sample uses. The stylesheet includes focus outlines, disabled states, and invalid-control borders. Override CSS custom properties on `:root` or a containing element:

```css
.profile-form {
    --ui-accent: #0f766e;
    --ui-radius: 0.75rem;
    --ui-space: 0.5rem;
}
```

Tokens are `--ui-accent`, `--ui-accent-content`, `--ui-accent-foreground`, `--ui-danger`, `--ui-danger-foreground`, `--ui-surface`, `--ui-control` (input/checkbox/outlined-button background), `--ui-text`, `--ui-muted`, `--ui-border`, `--ui-border-strong` (control bottom edge and checkbox border), `--ui-filled` / `--ui-filled-hover` (tinted backgrounds), `--ui-ring` (focus outline, defaults to the accent), `--ui-shadow`, `--ui-radius`, `--ui-space`, `--ui-height` (control and button height), and `--ui-avatar-size`. The checkbox check mark (`--ui-check`) and select chevron (`--ui-chevron`) are SVG data URLs; if you change `--ui-accent-foreground`, override `--ui-check` with a matching stroke color. `--ui-accent-content` is available for your own accent text. Add `.dark` to an ancestor (usually `<html>`) to select the built-in dark defaults; there is no theme manager, local-storage behavior, or JavaScript theme dependency. Caller classes are additive, not a guarantee of overriding CSS specificity.

### Copy a theme into app.css

Put overrides **after your imports**. With Tailwind v4, use semantic variables via `@theme`, just like other Tailwind colors. UI maps these to its own tokens; you do not need to edit the published `ui.css`.

**Purple (white text on a dark accent):**

```css
@theme {
    --color-accent: var(--color-purple-700);
    --color-accent-content: var(--color-purple-700);
    --color-accent-foreground: var(--color-white);
}
@layer theme {
    .dark {
        --color-accent: var(--color-purple-300);
        --color-accent-content: var(--color-purple-300);
        --color-accent-foreground: var(--color-gray-950);
    }
}
```

**Teal:** use the same block with `purple-700` changed to `teal-700` and `purple-300` changed to `teal-300`. For **blue**, use `blue-700` / `blue-300`. Dark variants use a light accent with dark button text. Avoid swapping only the background for an arbitrary light color while keeping white text.

Neutral surfaces have their own semantic tokens, so change the entire kit without remapping Tailwind's global gray palette:

```css
@theme {
    --color-ui-surface: var(--color-gray-50);
    --color-ui-text: var(--color-gray-950);
    --color-ui-muted: var(--color-gray-600);
    --color-ui-border: var(--color-gray-200);
    --color-ui-border-strong: var(--color-gray-300);
}
@layer theme {
    .dark {
        --color-ui-surface: var(--color-gray-950);
        --color-ui-text: var(--color-gray-50);
        --color-ui-muted: var(--color-gray-300);
        --color-ui-border: var(--color-gray-800);
        --color-ui-border-strong: var(--color-gray-700);
    }
}
```

Without Tailwind, use standard CSS variables instead of `@theme`:

```css
:root {
    --color-accent: #7e22ce;
    --color-accent-content: #7e22ce;
    --color-accent-foreground: #fff;
}
.dark {
    --color-accent: #d8b4fe;
    --color-accent-content: #d8b4fe;
    --color-accent-foreground: #030712;
}
```

Both paths only change CSS variables. Check contrast again when introducing your own colors, hover styles, or backgrounds; opacity on disabled controls is intentional.

<a name="complete-example"></a>

## Complete Example

The runnable sample is `/ui` in SampleApp:

- [`app/Live/UiForm.cs`](../samples/SampleApp/app/Live/UiForm.cs): name/bio/visibility validation and a boolean preference. `Save` validates without writing to a database.
- [`resources/views/live/ui-form.blade.html`](../samples/SampleApp/resources/views/live/ui-form.blade.html): all six components, accessible descriptions/errors, loading and disabled buttons.
- [`resources/views/home/Ui.blade.html`](../samples/SampleApp/resources/views/home/Ui.blade.html): demo page using the app layout.
- [`routes/web.cs`](../samples/SampleApp/routes/web.cs) and [`HomeController`](../samples/SampleApp/app/Http/Controllers/HomeController.cs): GET `/ui`, named `ui`.
- [`resources/views/live/post-form.blade.html`](../samples/SampleApp/resources/views/live/post-form.blade.html): integration into the existing post creation form, preserving its ordinary POST action and CSRF token.

With the [.NET 10 SDK and sample setup](installation.md) available, run these commands from `samples/SampleApp`:

```sh
npm install
npm run build
dotblaze serve
```

If the CLI tool is not installed, use `dotnet run` as the sample's direct CLI fallback. Open `/ui` on the URL printed by the server; it needs no sign-in. Submit an empty name to see a linked validation error. Enter a name, change visibility and toggle updates, then submit again: all values remain and the status says `Validated. This demo does not save data.` The interactive demo requires JavaScript; the controls themselves also work in ordinary HTML forms.

<a name="verification"></a>

## Verification

From the repository root:

```sh
dotnet test tests/SampleApp.Tests --filter "FullyQualifiedName~Ui"
```

This checks compiled Blade rendering, safe encoding, attribute forwarding, conditional booleans, and real HTTP Live updates including rejected visibility values.

With SampleApp running (default browser-test URL `http://127.0.0.1:5077`):

```sh
cd tests/Browser
npm install
npx playwright install chromium
node ui.e2e.js
```

Set `BASE_URL` if your server uses a different URL. The Playwright test checks labels, description/error associations, keyboard interaction, focus after DOM updates, loading text, disabled-state restoration, CSS loading, and control values through real server responses. It is also included in `npm test` and the existing browser CI job. This is not a complete screen-reader or cross-browser accessibility audit.
