# Registering assets

- [Add a page script](#add-a-page-script)

Panels load the default `panel.bundle.js` and panel stylesheet automatically. To use an ESM script or add an application theme, configure the provider.

```csharp
panel.UseEsm()
     .Theme("/css/admin-theme.css");
```

Place `admin-theme.css` under the app’s public `wwwroot/css` directory. Panel loads this stylesheet after its own styles. The ESM entry is `panel.esm.js`. Both variants include the UI and widget libraries. The layout loads Live separately.

<a name="add-a-page-script"></a>

## Add a page script

Serve the file as a static asset and add its tag using a [render hook](panel-advanced-render-hooks.md).

```csharp
panel.RenderHook(PanelsRenderHook.BodyEnd, () =>
    new Microsoft.AspNetCore.Html.HtmlString("<script type=\"module\" src=\"/js/admin.js\"></script>"));
```
