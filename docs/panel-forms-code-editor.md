# Code editor

The Panel and standalone form code editor uses **CodeMirror 6**, bundled locally without a CDN. It provides line numbers, syntax highlighting, bracket matching, folding, selection, undo/redo, and search. Without `Language()`, it edits plain text without syntax highlighting, as in Filament 5.

```csharp
using DotBlaze.Forms.Components;

CodeEditor.Make("Snippet").Language(CodeEditorLanguage.JavaScript);
CodeEditor.Make("Configuration").Language("JSON").Wrap();
CodeEditor.Make("PlainText"); // No syntax highlighting.
```

Pass the field to your form schema. Its value remains a string; highlighting does not execute code or validate JSON, SQL, or another language. Validate structured input separately before consuming it.

## Supported languages

All 13 built-in languages are bundled and work without fetching an external parser:

| Language | C# enum | String value |
| --- | --- | --- |
| C++ | `CodeEditorLanguage.Cpp` | `"cpp"` or `"C++"` |
| CSS | `CodeEditorLanguage.Css` | `"css"` |
| Go | `CodeEditorLanguage.Go` | `"go"` |
| HTML | `CodeEditorLanguage.Html` | `"html"` |
| Java | `CodeEditorLanguage.Java` | `"java"` |
| JavaScript | `CodeEditorLanguage.JavaScript` | `"javascript"` |
| JSON | `CodeEditorLanguage.Json` | `"json"` |
| Markdown | `CodeEditorLanguage.Markdown` | `"markdown"` |
| PHP | `CodeEditorLanguage.Php` | `"php"` |
| Python | `CodeEditorLanguage.Python` | `"python"` |
| SQL | `CodeEditorLanguage.Sql` | `"sql"` |
| XML | `CodeEditorLanguage.Xml` | `"xml"` |
| YAML | `CodeEditorLanguage.Yaml` | `"yaml"` |

String names are case-insensitive; existing `.Language("JSON")` calls remain supported. Unknown names are rejected rather than displayed as a language label without a working parser. C# is not a built-in language; add a custom language module if needed.

## Dynamic language

A resolver receives the form's string state. Changes take effect when the form re-renders. Use a fixed mapping instead of accepting arbitrary module URLs from users:

```csharp
Select.Make("Format").Options(new Dictionary<string, string>
{
    ["json"] = "JSON",
    ["python"] = "Python",
}).Live();

CodeEditor.Make("Source").Language(state =>
    state.GetValueOrDefault("Format") == "python" ? "python" : "json");
```

## Line wrapping

Long lines scroll horizontally by default. `Wrap()` enables soft wrapping without changing the stored text; `Wrap(false)` restores horizontal scrolling.

```csharp
CodeEditor.Make("Source").Language(CodeEditorLanguage.Html).Wrap();
```

## Custom languages

Like Filament, `Language()` also accepts a root-relative or HTTP(S) ES module URL. The module exports a default function receiving CodeMirror's `language`, `state`, and `view` modules and returns an extension or array of extensions. Use these supplied modules; bundling another CodeMirror runtime can cause incompatible-extension errors.

For example, bundle a legacy Nginx parser into your application's public assets:

```sh
npm install --save-dev @codemirror/legacy-modes esbuild
npx esbuild resources/js/code-editor-nginx.js --bundle --format=esm --outfile=wwwroot/js/code-editor-nginx.js
```

```javascript
// resources/js/code-editor-nginx.js
import { nginx } from '@codemirror/legacy-modes/mode/nginx';

export default ({ language: { StreamLanguage } }) => StreamLanguage.define(nginx);
```

```csharp
CodeEditor.Make("Configuration").Language("/js/code-editor-nginx.js");
```

Custom modules execute JavaScript in the application. Only configure trusted URLs; cross-origin modules also need appropriate CORS and CSP. If a module fails to load, the editor preserves the text and remains editable as plain text, with an accessible error and the loading placeholder retained.

## Loading, disabled and read-only states

```csharp
CodeEditor.Make("Source").LoadingPlaceholder("Preparing editor...");
CodeEditor.Make("Source").LoadingPlaceholder(null); // Restore default.
CodeEditor.Make("Source").ReadOnly();
CodeEditor.Make("Source").Disabled();
```

The placeholder accepts plain text and is announced as a loading status. Unlike Filament's Blade-view/Htmlable placeholder API, custom HTML placeholders and a global `configureUsing()` API are not provided here. Styling uses DotBlaze's panel theme, not a pixel-identical Filament skin.

The editor preserves the underlying textarea for native form submission and Live state binding. Server updates, disabled/read-only changes, and language changes synchronize without replacing the editor DOM. Tab remains available for keyboard navigation instead of trapping focus inside the editor. If the editor bundle cannot initialize, the textarea remains usable.

[View FormShowcaseResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs)
