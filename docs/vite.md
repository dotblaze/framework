# Vite

- [Production Assets](#production-assets)
- [Development Server](#development-server)
- [Configuration](#configuration)

<a name="production-assets"></a>

## Production Assets

`Vite` can render asset tags in both Blade and Razor:

```cshtml
@Vite.Assets("resources/js/app.js", "resources/css/app.css")
```

Configure Vite to emit a manifest and assets under `wwwroot/build`:

```javascript
// vite.config.mjs
import { defineConfig } from "vite";

export default defineConfig(({ command }) => ({
    base: command === "serve" ? "/" : "/build/",
    build: {
        outDir: "wwwroot/build",
        manifest: true,
        rollupOptions: {
            input: ["resources/js/app.js", "resources/css/app.css"],
        },
    },
}));
```

Install Vite with `npm install --save-dev vite`, then run `npx vite build`. `Vite.Assets` reads `wwwroot/build/.vite/manifest.json`, includes imported chunks and their CSS, and deduplicates tags within one call. JavaScript receives module script tags; CSS receives stylesheet tags; imported JavaScript receives module preload links.

`Vite.Asset("resources/js/app.js")` returns only the asset URL. URLs include the request's `PathBase`; set Vite's `base` to match the deployed asset URL prefix when hosting under a subpath. Missing manifests or entry names produce explicit errors.

<a name="development-server"></a>

## Development Server

Run `npx vite --host localhost --port 5173 --strictPort`. Put its URL in `wwwroot/hot`:

```text
http://localhost:5173
```

In the ASP.NET Core `Development` environment, the hot file makes `Vite.Assets` use that server and include `/@vite/client`. Configure Vite's allowed CORS origin to match the application's development URL when they run on different origins.

Remove the hot file when switching back to built assets. Production ignores hot files and always uses the manifest. Hot files accept only HTTP(S) URLs.

<a name="configuration"></a>

## Configuration

Optional settings in `config/Vite.cs`:

```csharp
public class ViteConfig : ConfigFile
{
    public override object Values() => new
    {
        build_directory = "build",
        hot_file = "wwwroot/hot",
    };
}
```

`build_directory` is relative to the web root; `hot_file` is absolute or relative to the application content root. Entry names and manifest asset paths must be relative and cannot contain path traversal.

The template's Tailwind CLI build remains available. Applications opting into Vite supply their Vite configuration and frontend dependencies.
