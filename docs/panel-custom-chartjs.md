# Use Chart.js on a custom panel page

Built-in panel charts use ECharts. That does not prevent application pages from using Chart.js independently: import your own Chart.js dependency, pass its native configuration to `new Chart(canvas, config)`, and own that instance's lifecycle. Do not pass Chart.js options to built-in ECharts components or depend on a framework-provided `window.Chart`.

## Working sample

After signing in to SampleApp with a verified account, open **Insights → Custom Chart.js** at `/admin/chartjs-example`.

- [Page class](../samples/SampleApp/app/Panel/Pages/ChartJsExample.cs): discovered by the existing `DiscoverPages` registration; no extra route is needed.
- [Page view](../samples/SampleApp/resources/views/panel/chartjs-example.blade.html): native configuration example, labelled canvas, and an always-visible data table.
- [Page-only JavaScript](../samples/SampleApp/resources/js/chartjs-example.js): imports `Chart` from `chart.js/auto`; the table is the source of chart labels and values.
- [Page-only styles](../samples/SampleApp/resources/js/chartjs-example.css): separate light/dark colors, a sized responsive container, and a table-only print/forced-colors presentation.
- [Sample build configuration](../samples/SampleApp/package.json).

The dataset is illustrative, not a query of application records. The page inherits the panel's access controls.

## Build the local assets

From the repository root:

```sh
npm --prefix samples/SampleApp install
npm --prefix samples/SampleApp run build:chartjs
```

The normal `npm --prefix samples/SampleApp run build` also builds this example through its `postbuild` hook. The CSS-only `dev` command does not rebuild this JavaScript; rerun `build:chartjs` after editing it.

SampleApp pins Chart.js **4.6.2** and esbuild **0.28.2** as its own development dependencies. It has no Vite pipeline, so the sample uses a single esbuild command rather than introducing a second asset framework. The result is:

| Output | Served URL |
| --- | --- |
| `samples/SampleApp/wwwroot/build/chartjs-example.js` | `/build/chartjs-example.js` |
| `samples/SampleApp/wwwroot/build/chartjs-example.css` | `/build/chartjs-example.css` |

Deploy both generated files with SampleApp. They are ignored build outputs, not checked-in source. No CDN or import map is needed; the ES module contains Chart.js and its dependencies and loads only from this page. The imported constructor is module-local, so it neither reads nor overwrites `window.Chart` and cannot replace the framework's ECharts renderer.

## Configure and dispose the chart

The view shows the essential Chart.js configuration:

```js
new Chart(canvas, {
    type: 'bar',
    data: {
        labels: ['Draft', 'Review', 'Published'],
        datasets: [{ label: 'Posts', data: [8, 5, 12] }]
    },
    options: {
        responsive: true,
        maintainAspectRatio: false,
        scales: { y: { beginAtZero: true } }
    }
});
```

Change `type`, `data`, and `options` in the page's JavaScript using the Chart.js API, not ECharts' `series`/`xAxis` format. For real data, render an HTML-encoded table from authorized server-side values and retain the accessible table as the source of truth. Avoid interpolating untrusted strings into executable JavaScript.

The sample's custom element creates a chart when connected and destroys it when disconnected. Chart.js handles resizing inside the fixed-height container and removes its resize observer on destruction. The panel's `fi-theme-changed` event recreates the chart with updated CSS colors; the event handler is removed with the element. Animations are disabled. If drawing fails, a status message points to the still-usable table. Print and forced-color modes show the table instead of depending on canvas color reproduction.
