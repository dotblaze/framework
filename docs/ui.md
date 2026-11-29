# UI Kit

- [Scope and Setup](#setup)
- [Additional components](#additional-components)
- [Components](#components)
    - [Avatar](#avatar)
    - [Button](#button)
    - [Field](#field)
    - [Input](#input)
    - [Textarea](#textarea)
    - [Select](#select)
    - [Combobox (searchable select)](#combobox)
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

Templates and CSS ship inside the NuGet package; adding a component does not fetch files from a remote registry. The catalog has 22 components: accordion, avatar, badge, breadcrumbs, button, callout, card, checkbox, combobox, field, heading, input, progress, radio, select, separator, skeleton, slider, switch, text, textarea, and toggle. The kit has no icon pack or npm dependency of its own, and its controls use native HTML/CSS, while [Live](live.md) handles interactive requests. The one exception is the opt-in [combobox](#combobox), which ships a small dependency-free script that is published only when you add that component. Modal, dropdown menu, and date picker widgets are not in the catalog yet.

Enable the existing [component tag helper](views.md#enabling-components) in `_ViewImports.cshtml`. The standard app already has `@addTagHelper *, DotBlaze` and `@using DotBlaze`. For Live forms, include `{{ Live.Scripts() }}` in the layout; ordinary HTML forms need no Live script. The installer does not rewrite your layout or npm configuration. With the standard Tailwind setup, views under `resources/views` are already scanned and UI uses plain CSS class names. Custom build setups must include the published stylesheet themselves.

Both Blade and Razor views can use `<x-ui.*>` tags. In Razor callers, replace Blade `{{ expression }}` attribute values with `@expression`. Components are copied source, not automatically updated runtime views: upgrading the package updates the catalog, **not your customized files**. Review and merge new templates/styles deliberately when upgrading.

<a name="components"></a>

## Components

| Component | Behavior |
|---|---|
| `<x-ui.avatar src="/avatar.jpg" alt="Profile photo" />` | Image avatar; omit `src` and set `initials="AB"` for a text fallback. Give informative avatars `alt`; empty alt means decorative. |
| `<x-ui.field for="id" label="Name">` | Required `for` matches its control's `id`. Optional `description` and `error` render associated text. Its slot holds one control. Other attributes (including `class`) belong to the field wrapper; `label-class`, `description-class`, and `error-class` style those parts. |
| `<x-ui.input />` | Native input, defaults to `type="text"`. Pass `type="email"`, `name`, `value`, `required`, etc. |
| `<x-ui.textarea>Text</x-ui.textarea>` | Native textarea, defaults to four rows. Initial text is the slot, not a `value` attribute. |
| `<x-ui.select>…</x-ui.select>` | Native select. Supply option elements in the slot; use `selected` for server-rendered defaults. |
| `<x-ui.combobox>…</x-ui.combobox>` | Searchable select, single or `multiple`. Supply option/optgroup elements in the slot like a native select; attributes go to the native select inside. Optional `placeholder` and `empty` (no-results text). `class` styles the outer wrapper (layout/width); `control-class`, `listbox-class`, `option-class`, and `chip-class` style the parts. Needs `ui-combobox.js`; without it the native select is shown. |
| `<x-ui.checkbox />` | Native checkbox. Supply a label through a field or an external `<label for>`. Pass `checked` for its initial state. |
| `<x-ui.button>Save</x-ui.button>` | Native button, defaults to `type="button"`. Variants: `primary` (default), `secondary` (outlined), `filled`, `ghost`, `danger`. Unknown variants fall back to primary. Sizes: default (40px), `size="sm"` (32px), `size="xs"` (24px). |

Controls forward `live:*`, `aria-*`, `data-*`, `id`, `name`, and other attributes to the actual control, not a wrapper. Caller classes are appended to the kit class and **override it**; see [Overriding and combining with classes](#classes). Boolean expressions behave like native Razor attributes: false/null omit an attribute and true emits it. A literal `disabled="false"` is still a **disabled HTML control**; use a boolean expression instead. Minimized `disabled` and `checked` are supported.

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

<a name="combobox"></a>

### Combobox (searchable select)

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/ui/combobox-dark.png">
  <img src="images/ui/combobox.png" alt="Combobox: a single select showing Indonesia, and a multiple select with chips whose list is filtered by a search">
</picture>

```sh
dotblaze ui component add combobox
```

This copies `resources/views/components/ui/combobox.blade.html` and **`wwwroot/js/ui-combobox.js`**. Load the script once in your layout, after `{{ Live.Scripts() }}` when the page uses Live:

```html
<script defer src="~/js/ui-combobox.js" asp-append-version="true"></script>
```

It is a plain static file (about 15 KB unminified, no dependencies, no bundler step). Pages without a combobox can load it at no cost; it does nothing until it finds one.

```html
<label for="country">Country</label>
<x-ui.combobox id="country" name="Country" placeholder="Select a country…">
    <option value="">Select a country…</option>
    <option value="id" selected>Indonesia</option>
    <option value="jp">Japan</option>
    <option value="nl">Netherlands</option>
</x-ui.combobox>

<label for="languages">Languages</label>
<x-ui.combobox id="languages" name="Languages" multiple placeholder="Search languages…" empty="No languages found">
    <optgroup label="Southeast Asia">
        <option value="id" selected>Indonesian</option>
        <option value="jv">Javanese</option>
    </optgroup>
    <optgroup label="Other">
        <option value="en" selected>English</option>
        <option value="ja">Japanese</option>
    </optgroup>
</x-ui.combobox>
```

**How it works.** The component renders an ordinary `<select>` (with your `id`, `name`, `multiple`, `live:model`, `required`, `aria-*`, …) plus an empty container. The script hides the select visually and builds a search input and option list next to it. **The native select remains the source of truth**: choosing an option sets `option.selected` and fires `input`/`change` on the select, so form posts, `live:model`, and server-rendered `selected` behave exactly as for `<x-ui.select>`. Without the script (or with JavaScript disabled) the native select is used as is, so the form still works.

- **Search** filters the rendered options by text, case- and accent-insensitive (`indo` matches "Indonesia"). Optgroup labels stay above their matching options. `empty` sets the text shown when nothing matches (default "No results").
- **Single:** the closed control shows the selected option's text. Opening it clears the text for searching and shows the current value as a hint; Escape or leaving the field restores it. An option with `value=""` acts as "nothing selected" and its text is the default placeholder.
- **Multiple:** selected options appear as chips with remove buttons; the list stays open while you toggle options (checked options show a check mark). Options with `value=""` are not listed.
- **Keyboard:** <kbd>↓</kbd>/<kbd>↑</kbd> open the list and move, <kbd>Home</kbd>/<kbd>End</kbd> jump to the first/last option while open, <kbd>Enter</kbd> selects (and does not submit the form while the list is open), <kbd>Esc</kbd> closes, <kbd>Tab</kbd> closes without selecting, and in a multiple combobox <kbd>Backspace</kbd> in an empty search removes the last chip. Disabled options are skipped.
- **Accessibility:** it follows the WAI-ARIA combobox pattern (`role="combobox"` input with `aria-expanded`, `aria-controls`, `aria-activedescendant`; `role="listbox"` with `aria-selected` options and `aria-multiselectable` for multiple). The `<label for>`, `aria-describedby`, `aria-invalid`, `required`, and `disabled` of the select are mirrored onto the search input, and clicking the label focuses the search. A "no results" message is announced through a status region.

**With Live**, bind the select as usual. A multiple select binds to a list:

```html
<x-ui.field for="ui-languages" label="Languages" error="{{ Model.Error("Languages") }}">
    <x-ui.combobox id="ui-languages" name="Languages" multiple live:model="Languages" placeholder="Search languages…"
                   aria-invalid="{{ Model.Error("Languages") is null ? "false" : "true" }}"
                   aria-describedby="{{ Model.Error("Languages") is null ? null : "ui-languages-error" }}">
        @foreach (var (code, language) in UiForm.LanguageNames)
            <option value="{{ code }}" selected="{{ Model.Languages.Contains(code) }}">{{ language }}</option>
        @endforeach
    </x-ui.combobox>
</x-ui.field>
```

```csharp
public List<string> Languages { get; set; } = [];
```

The enhanced UI is marked `live:ignore` and survives re-renders, including while it is open and focused; after each update it re-reads the select, so server-side changes to options, selection, and validation state appear immediately. Comboboxes added later (Live navigation, lazy components) are enhanced automatically; call `DotBlazeCombobox.enhance(element)` for markup you insert yourself. Always validate the submitted values on the server: the list only offers choices.

Limits of this version: filtering is done in the browser over the options already rendered, so it suits lists up to a few hundred items; there is no server-side search, free-text entry, or creating new options yet. The option list opens below the control and can be clipped by an ancestor with `overflow: hidden`.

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

<a name="additional-components"></a>

## Additional components

These use native HTML and need no additional JavaScript. They are DotBlaze implementations, not a claim of full Flux API compatibility. Upgrade/merge published `ui.css` when adding newly released components: install deliberately does not overwrite existing CSS.

<a name="accordion"></a>

### Accordion

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/ui/accordion-dark.png">
  <img src="images/ui/accordion.png" alt="Accordion component example">
</picture>

```sh
dotblaze ui component add accordion
```

```html
<x-ui.accordion heading="Can I customize components?" name="catalog-faq" open>Yes. Published Blade files belong to your application.</x-ui.accordion>
<x-ui.accordion heading="Does this need JavaScript?" name="catalog-faq">No. This uses native HTML details and summary.</x-ui.accordion>
```

One disclosure per tag. Required `heading`; native `open` expands it initially. Give siblings the same `name` for exclusive opening in supporting browsers. Space/Enter toggle the focused summary. No special disabled or transition prop, nested heading slots, or custom find-in-page behavior is promised: this follows native details/summary behavior.

<a name="badge"></a>

### Badge

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/ui/badge-dark.png">
  <img src="images/ui/badge.png" alt="Badge component example">
</picture>

```sh
dotblaze ui component add badge
```

```html
<div class="flex gap-3"><x-ui.badge>Draft</x-ui.badge><x-ui.badge variant="success">Published</x-ui.badge><x-ui.badge variant="warning">Pending</x-ui.badge><x-ui.badge variant="danger">Failed</x-ui.badge></div>
```

Variants: neutral (default), success, warning, danger. Unknown variants fall back to neutral. Keep meaningful status text instead of relying only on color.

<a name="breadcrumbs"></a>

### Breadcrumbs

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/ui/breadcrumbs-dark.png">
  <img src="images/ui/breadcrumbs.png" alt="Breadcrumbs component example">
</picture>

```sh
dotblaze ui component add breadcrumbs
```

```html
<x-ui.breadcrumbs><li><a href="/">Home</a></li><li><a href="/ui">Components</a></li><li aria-current="page">Settings</li></x-ui.breadcrumbs>
```

Supply ordered `<li>` children and `aria-current="page"` on the current item. Default landmark label is Breadcrumb; override `aria-label` when several trails exist.

<a name="callout"></a>

### Callout

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/ui/callout-dark.png">
  <img src="images/ui/callout.png" alt="Callout component example">
</picture>

```sh
dotblaze ui component add callout
```

```html
<x-ui.callout heading="Your changes are saved">Continue editing or return to your dashboard.</x-ui.callout>
```

Optional `heading`, neutral or danger `variant`. Static callouts do not announce automatically. Explicitly use `role="alert"` for dynamically inserted urgent content, or `role="status"` for non-urgent updates.

<a name="card"></a>

### Card

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/ui/card-dark.png">
  <img src="images/ui/card.png" alt="Card component example">
</picture>

```sh
dotblaze ui component add card
```

```html
<x-ui.card><h3 class="font-semibold mb-2">Project settings</h3><p>Manage the details of your workspace.</p></x-ui.card>
```

An ordinary div container with padding and a slot. Supply your own headings, controls and spacing. Utilities override default styling.

<a name="heading"></a>

### Heading

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/ui/heading-dark.png">
  <img src="images/ui/heading.png" alt="Heading component example">
</picture>

```sh
dotblaze ui component add heading
```

```html
<x-ui.heading level="2">Build something useful</x-ui.heading>
```

`level` selects a real h1–h6 element (default 2). Invalid levels fail rendering. Use levels for document structure and utility classes for visual size.

<a name="progress"></a>

### Progress

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/ui/progress-dark.png">
  <img src="images/ui/progress.png" alt="Progress component example">
</picture>

```sh
dotblaze ui component add progress
```

```html
<label for="catalog-progress" class="ui-label mb-3 block">Upload progress: 65%</label><x-ui.progress id="catalog-progress" value="65" max="100">65%</x-ui.progress>
```

Native progress element, default max 100. Supply value for determinate progress; omit it for native indeterminate progress. Supply a label or aria-label. No upload tracking/polling is added automatically; indeterminate styling follows the browser.

<a name="radio"></a>

### Radio

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/ui/radio-dark.png">
  <img src="images/ui/radio.png" alt="Radio component example">
</picture>

```sh
dotblaze ui component add radio
```

```html
<fieldset class="grid gap-3"><legend class="ui-label mb-3">Delivery method</legend><label class="flex gap-3 items-center"><x-ui.radio name="delivery" value="email" checked /> Email</label><label class="flex gap-3 items-center"><x-ui.radio name="delivery" value="sms" /> SMS</label><label class="flex gap-3 items-center"><x-ui.radio name="delivery" value="post" disabled /> Post (unavailable)</label></fieldset>
```

Native radio input. Same name groups options; values identify choices. Label each input and use a fieldset/legend for the group. `live:model="Delivery"` binds a string property. Arrow keys and disabled states retain native behavior.

<a name="separator"></a>

### Separator

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/ui/separator-dark.png">
  <img src="images/ui/separator.png" alt="Separator component example">
</picture>

```sh
dotblaze ui component add separator
```

```html
<p>Account details</p><x-ui.separator /><p>Notification preferences</p>
```

Native horizontal thematic break (`hr`). Use a CSS border instead when the separator is purely decorative.

<a name="skeleton"></a>

### Skeleton

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/ui/skeleton-dark.png">
  <img src="images/ui/skeleton.png" alt="Skeleton component example">
</picture>

```sh
dotblaze ui component add skeleton
```

```html
<div aria-busy="true" aria-label="Loading profile" class="grid gap-3"><x-ui.skeleton class="w-1/3 h-5" /><x-ui.skeleton /><x-ui.skeleton class="w-2/3" /></div>
```

Static decorative placeholder, hidden from assistive technology. Size through classes/style; give the loading region an accessible name and aria-busy. No animation or fake content is generated.

<a name="slider"></a>

### Slider

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/ui/slider-dark.png">
  <img src="images/ui/slider.png" alt="Slider component example">
</picture>

```sh
dotblaze ui component add slider
```

```html
<label for="catalog-volume" class="ui-label mb-3 block">Volume</label><x-ui.slider id="catalog-volume" name="volume" min="0" max="100" step="5" value="50" />
```

Native range input; min/max/step/value are forwarded. Use a label and `live:model.change="Volume"` for Live numeric state. Keyboard changes/clamping follow browser semantics; validate values on the server too.

<a name="switch"></a>

### Switch

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/ui/switch-dark.png">
  <img src="images/ui/switch.png" alt="Switch component example">
</picture>

```sh
dotblaze ui component add switch
```

```html
<div class="grid gap-4"><label class="flex gap-3 items-center"><x-ui.switch name="notifications" checked /> Notifications</label><label class="flex gap-3 items-center"><x-ui.switch name="marketing" /> Marketing emails</label><label class="flex gap-3 items-center"><x-ui.switch disabled /> Unavailable</label></div>
```

Native checkbox with role=switch. `live:model="Notifications"` binds a boolean. Label it. checked/disabled/required/name/value retain native semantics; unchecked ordinary POST fields are omitted.

<a name="text"></a>

### Text

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/ui/text-dark.png">
  <img src="images/ui/text.png" alt="Text component example">
</picture>

```sh
dotblaze ui component add text
```

```html
<x-ui.text>A readable paragraph using the muted theme color and comfortable line height.</x-ui.text>
```

A paragraph with muted theme color. Slots can contain markup; use encoded Blade expressions for user content.

<a name="toggle"></a>

### Toggle

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/ui/toggle-dark.png">
  <img src="images/ui/toggle.png" alt="Toggle component example">
</picture>

```sh
dotblaze ui component add toggle
```

```html
<div class="flex gap-3"><x-ui.toggle name="bold" label="Bold" checked /><x-ui.toggle name="italic" label="Italic" /><x-ui.toggle label="Locked" disabled /></div>
```

Required encoded `label`. A native checkbox styled as a selectable button, with checkbox semantics rather than aria-pressed. Space toggles it; attributes/classes target the input. Bind a boolean with live:model. Disabled controls remain non-interactive.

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

Then regenerate all 44 images (22 components × two themes):

```sh
npm --prefix tests/Browser run screenshots:ui
```

The [script](../tests/Browser/ui.screenshots.js) builds the sample CSS and .NET app, migrates an isolated temporary SQLite database, starts the sample on an available loopback port, and captures each `[data-ui-preview]` section from `/ui` (the combobox is captured open, filtered by a search). It stops the server in cleanup. It does not migrate or write the application's normal database/storage. Temporary run files and logs remain under the printed system-temp path for troubleshooting.

Images are written to `docs/images/ui/<component>.png` (light fallback) and `<component>-dark.png`, overwriting previously generated images. The script captures both browser color schemes and applies the matching `.dark` class to the sample; preview cards and native controls use the same theme. Dark defaults use neutral zinc (`#18181b`). The sample bundles the Inter variable font (copied from `@fontsource-variable/inter` by `npm run build`), so screenshots do not depend on the operating system's default sans-serif font. Areas outside the rounded cards are transparent, and the script checks the PNG corner alpha values so no white corners are baked into either theme. The viewport, locale, and device scale are fixed; animations are disabled and fonts/images are awaited. Browser text-rendering differences between operating systems may still affect individual pixels. The script checks that the expected components rendered, UI CSS loaded with matching card/background colors, and no browser errors occurred. It also loads the actual `<picture>` snippets from this document and verifies that all 22 selected images switch dark → light → dark without a page reload.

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

- [Overriding and combining with classes](#classes)
- [Theme tokens](#tokens)
- [Copy a theme into app.css](#copy-a-theme)

<a name="classes"></a>

### Overriding and combining with classes

Every rule in `ui.css` lives in the CSS cascade layer **`components`**. Tailwind v4 puts its utilities in the later `utilities` layer, and any CSS of yours that is not in a layer comes after both, so **a class you pass always wins over the kit's own style, regardless of selector specificity**, including hover, dark-mode, and variant rules. You do not need `!important` or Tailwind's `!` prefix.

```html
{{-- Combine: keep the variant and size, change only what you name. --}}
<x-ui.button class="rounded-full bg-emerald-600 px-6 text-white hover:bg-emerald-700">Rounded emerald</x-ui.button>
<x-ui.button variant="secondary" size="sm" class="border-dashed">Dashed small</x-ui.button>
<x-ui.input id="search" class="h-12 rounded-full px-5" placeholder="Search…" />
<x-ui.checkbox class="size-6 rounded-full checked:border-emerald-600 checked:bg-emerald-600" />
<x-ui.avatar initials="TW" class="rounded-lg bg-emerald-600 text-white" />
```

`class` goes to the element the component renders: the button, input, textarea, select, checkbox, or avatar. Components with several parts accept a class attribute per part:

| Component | `class` goes to | Part attributes |
|---|---|---|
| `<x-ui.field>` | the wrapper `div` | `label-class`, `description-class`, `error-class` |
| `<x-ui.combobox>` | the outer wrapper (set width/margins here; the list matches its width) | `control-class` (the visible control, and the native select used without JavaScript), `listbox-class`, `option-class`, `chip-class` |

```html
<x-ui.field for="search" label="Search" label-class="text-xs uppercase tracking-wide" error-class="font-normal">
    <x-ui.input id="search" />
</x-ui.field>

<x-ui.combobox id="tags" name="Tags" multiple class="max-w-sm" control-class="rounded-2xl"
               listbox-class="rounded-2xl" option-class="rounded-xl" chip-class="rounded-full bg-emerald-100 text-emerald-800">
    …
</x-ui.combobox>
```

The kit classes are public too, so you can apply them to plain elements, for example a link that looks like a button: `<a href="/docs" class="ui-button ui-button-ghost">Docs</a>`. The available classes are `ui-button` with `ui-button-primary|secondary|filled|ghost|danger` and `ui-button-sm|xs`, `ui-control` (input, textarea, select), `ui-checkbox`, `ui-avatar`, `ui-field`, `ui-label`, `ui-description`, and `ui-error`.

Classes change one element; to restyle the whole kit consistently, change the [theme tokens](#tokens) instead. Two notes:

- Utility classes must appear in files Tailwind scans. Classes written in your views (including part attributes) are found by the standard `@source "../views"`; classes built at runtime from strings are not.
- Plain CSS overrides work the same way: an unlayered rule such as `.ui-button { border-radius: 9999px; }` in your `app.css` overrides the kit. If you put your own CSS in a layer, declare it after `components` (for example in `utilities`). An app that copied `ui.css` before this change has unlayered kit rules, so utilities do not override them; republish or wrap that file's rules in `@layer components { … }`.

<a name="tokens"></a>

### Theme tokens

The default look is a neutral zinc palette: 40px controls, 14px text, 8px radius, light borders with a slightly stronger bottom edge and a subtle shadow, and a dark primary button (white in dark mode). The kit inherits your page font; it looks best with a modern sans-serif such as Inter, which the sample uses. The stylesheet includes focus outlines, disabled states, and invalid-control borders. Override CSS custom properties on `:root` or a containing element (in unlayered CSS, or any layer after `components`):

```css
.profile-form {
    --ui-accent: #0f766e;
    --ui-radius: 0.75rem;
    --ui-space: 0.5rem;
}
```

Tokens are `--ui-accent`, `--ui-accent-content`, `--ui-accent-foreground`, `--ui-danger`, `--ui-danger-foreground`, `--ui-surface`, `--ui-control` (input/checkbox/outlined-button background), `--ui-text`, `--ui-muted`, `--ui-border`, `--ui-border-strong` (control bottom edge and checkbox border), `--ui-filled` / `--ui-filled-hover` (tinted backgrounds), `--ui-ring` (focus outline, defaults to the accent), `--ui-shadow`, `--ui-radius`, `--ui-space`, `--ui-height` (control and button height), and `--ui-avatar-size`. The checkbox check mark (`--ui-check`) and select chevron (`--ui-chevron`) are SVG data URLs; if you change `--ui-accent-foreground`, override `--ui-check` with a matching stroke color. `--ui-accent-content` is available for your own accent text. Add `.dark` to an ancestor (usually `<html>`) to select the built-in dark defaults; there is no theme manager, local-storage behavior, or JavaScript theme dependency.

<a name="copy-a-theme"></a>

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
- [`resources/views/live/ui-form.blade.html`](../samples/SampleApp/resources/views/live/ui-form.blade.html): the form components including a multiple combobox bound to a list, accessible descriptions/errors, loading and disabled buttons.
- [`resources/views/home/Ui.blade.html`](../samples/SampleApp/resources/views/home/Ui.blade.html): demo page using the app layout, including a **Custom classes** section that overrides and combines kit styles with utility classes and part attributes.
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

This checks compiled Blade rendering, safe encoding, attribute forwarding, conditional booleans, and real HTTP Live updates including rejected visibility and language values.

With SampleApp running (default browser-test URL `http://127.0.0.1:5077`):

```sh
cd tests/Browser
npm install
npx playwright install chromium
node ui.e2e.js
node ui.combobox.e2e.js
```

Set `BASE_URL` if your server uses a different URL. The Playwright test checks labels, description/error associations, keyboard interaction, focus after DOM updates, loading text, disabled-state restoration, CSS loading, and control values through real server responses. `ui.combobox.e2e.js` covers the combobox: the native fallback with JavaScript disabled, label focus and ARIA wiring, search and keyboard selection, single and multiple modes, Enter not submitting the form, and Live round trips, validation, and morphs while it is open. `ui.e2e.js` also checks that utility classes and part attributes override the kit styles in the built CSS. Both are included in `npm test` and the existing browser CI job. This is not a complete screen-reader or cross-browser accessibility audit.
