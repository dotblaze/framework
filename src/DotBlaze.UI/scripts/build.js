import { build, context } from "esbuild";
import { copyFileSync, mkdirSync, readFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = fileURLToPath(new URL("../", import.meta.url));
const licenses = ['marked/LICENSE', 'turndown/LICENSE', 'quill/LICENSE', 'dompurify/LICENSE', 'dompurify/LICENSE-MPL', 'echarts/LICENSE', 'echarts/NOTICE', 'zrender/LICENSE', 'tslib/LICENSE.txt', 'flatpickr/LICENSE.md', 'sortablejs/LICENSE', 'parchment/LICENSE', 'quill-delta/LICENSE', 'eventemitter3/LICENSE', 'lodash-es/LICENSE', 'lodash.clonedeep/LICENSE', 'lodash.isequal/LICENSE', 'fast-diff/LICENSE'];
licenses.push(...['filepond', 'filepond-plugin-file-validate-type', 'filepond-plugin-file-validate-size', 'filepond-plugin-image-preview', 'filepond-plugin-image-exif-orientation', 'filepond-plugin-image-crop', 'filepond-plugin-image-resize', 'filepond-plugin-image-transform', 'cropperjs'].map(name => name + '/LICENSE'));
const uploadStyles = ['filepond/dist/filepond.min.css', 'filepond-plugin-image-preview/dist/filepond-plugin-image-preview.min.css', 'cropperjs/dist/cropper.min.css'].map(file => readFileSync(path.join(root, 'node_modules', file), 'utf8')).join('\n');
const lock = JSON.parse(readFileSync(path.join(root, 'package-lock.json'), 'utf8'));
for (const key of Object.keys(lock.packages)) if (/^node_modules\/(?:@codemirror\/|@lezer\/|codemirror$|crelt$|style-mod$|w3c-keyname$)/.test(key)) licenses.push(key.slice('node_modules/'.length) + '/LICENSE');
const notices = licenses.map(file => file + "\n" + readFileSync(path.join(root, "node_modules", file), "utf8")).join("\n\n");
const sample = path.resolve(root, "../../samples/SampleApp/wwwroot");
// Keep Leaflet and drawing code out of the regular panel/component bundles.
const mapsOptions = {
  absWorkingDir: root, entryPoints: ['../DotBlaze.Panel/assets/js/maps.js'],
  outdir: '../DotBlaze.Panel/assets', bundle: true, minify: true, format: 'esm', platform: 'browser',
  nodePaths: [path.join(root, 'node_modules')], loader: { '.png': 'dataurl', '.svg': 'dataurl' },
  banner: { js: '/*!\n' + readFileSync(path.join(root, 'node_modules/leaflet/LICENSE'), 'utf8') + '\n' + readFileSync(path.resolve(root, '../DotBlaze.Panel/assets/js/leaflet-draw.LICENSE'), 'utf8') + '\n*/' },
  plugins: [{ name: 'leaflet-draw-local', setup(build) {
    // Leaflet.draw expects a free L variable; bind it locally rather than changing window.L.
    build.onLoad({ filter: /leaflet-draw[/\\\\]dist[/\\\\]leaflet\.draw\.js$/ }, args => ({
      contents: 'import L from ' + JSON.stringify(path.resolve(root, '../DotBlaze.Panel/assets/js/leaflet.js').replaceAll('\\', '/')) + ';\n' + readFileSync(args.path, 'utf8'), loader: 'js', resolveDir: path.dirname(args.path),
    }));
  } }],
};
if (process.argv.includes('--watch')) await (await context(mapsOptions)).watch();
else await build(mapsOptions);
const calendarOptions = {
  absWorkingDir: root, entryPoints: ['../DotBlaze.Panel/assets/js/calendar.js'],
  outdir: '../DotBlaze.Panel/assets', bundle: true, minify: true, format: 'esm', platform: 'browser',
  nodePaths: [path.join(root, 'node_modules')],
  banner: { js: '/*!\n' + readFileSync(path.resolve(root, '../DotBlaze.Panel/assets/js/calendar.LICENSE'), 'utf8') + '\n' + readFileSync(path.join(root, 'node_modules/svelte/LICENSE.md'), 'utf8') + '\n*/' },
};
if (process.argv.includes('--watch')) await (await context(calendarOptions)).watch();
else await build(calendarOptions);
for (const format of ["iife", "esm"]) {
  const suffix = format === "esm" ? "esm" : "bundle";
  const ui = "DotBlaze.UI/assets/ui." + suffix;
  const panel = "DotBlaze.Panel/assets/panel." + suffix;
  const entryPoints = [
    { in: "js/index.js", out: ui },
    { in: "../DotBlaze.Panel/assets/js/index.js", out: panel },
  ];
  const sampleFiles = [[ui + ".js", "js"]];
  if (format === "iife") {
    entryPoints.push({ in: "css/ui.widgets.css", out: "DotBlaze.UI/assets/ui.widgets" });
    entryPoints.push({ in: "../DotBlaze.Panel/assets/css/index.css", out: panel });
    entryPoints.push({ in: "../DotBlaze.Panel/assets/js/components.js", out: "DotBlaze.Panel/assets/components" });
    entryPoints.push({ in: "standalone-components.css", out: "DotBlaze.Panel/assets/components" });
    sampleFiles.push(["DotBlaze.UI/assets/ui.widgets.css", "css"]);
  }
  const options = {
    absWorkingDir: root, outdir: "..", entryPoints,
    bundle: true, minify: true, platform: "browser", format, nodePaths: [path.join(root, 'node_modules')],
    banner: { js: "/*!\n" + notices.replaceAll("*/", "* /").replaceAll("\r\n", "\n") + "\n*/" },
    plugins: [{
      name: "standalone-component-styles",
      setup(build) {
        build.onResolve({ filter: /^standalone-components\.css$/ }, () => ({ path: "standalone-components.css", namespace: "components" }));
        build.onLoad({ filter: /.*/, namespace: "components" }, () => {
          const directory = path.resolve(root, "../DotBlaze.Panel/assets/css");
          const files = ["20-page.css", "30-forms.css", "35-schemas.css", "40-tables.css", "50-infolists.css", "media.css", "60-widgets.css", "80-actions.css"].map(name => path.join(directory, name));
          const defaults = path.join(directory, "components.css");
          return { contents: uploadStyles + '\n' + readFileSync(defaults, "utf8") + "\n@scope (.db-components) {\n" + files.map(file => readFileSync(file, "utf8")).join("\n") + "\n}", loader: "css", watchFiles: [defaults, ...files] };
        });
      },
    }, {
      name: "sample-assets",
      setup(build) {
        build.onEnd(result => {
          if (result.errors.length) return;
          for (const [file, directory] of sampleFiles) {
            mkdirSync(path.join(sample, directory), { recursive: true });
            copyFileSync(path.resolve(root, "..", file), path.join(sample, directory, path.basename(file)));
          }
        });
      },
    }],
  };
  if (process.argv.includes("--watch")) await (await context(options)).watch();
  else await build(options);
}
