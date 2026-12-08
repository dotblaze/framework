import { build, context } from "esbuild";
import { copyFileSync, mkdirSync, readFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = fileURLToPath(new URL("../", import.meta.url));
const licenses = ['marked/LICENSE', 'turndown/LICENSE', 'quill/LICENSE', 'dompurify/LICENSE', 'dompurify/LICENSE-MPL', 'chart.js/LICENSE.md', '@kurkle/color/LICENSE', 'flatpickr/LICENSE.md', 'sortablejs/LICENSE', 'parchment/LICENSE', 'quill-delta/LICENSE', 'eventemitter3/LICENSE', 'lodash-es/LICENSE', 'lodash.clonedeep/LICENSE', 'lodash.isequal/LICENSE', 'fast-diff/LICENSE'];
const notices = licenses.map(file => file + "\n" + readFileSync(path.join(root, "node_modules", file), "utf8")).join("\n\n");
const sample = path.resolve(root, "../../samples/SampleApp/wwwroot");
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
    bundle: true, minify: true, platform: "browser", format,
    banner: { js: "/*!\n" + notices.replaceAll("*/", "* /").replaceAll("\r\n", "\n") + "\n*/" },
    plugins: [{
      name: "standalone-component-styles",
      setup(build) {
        build.onResolve({ filter: /^standalone-components\.css$/ }, () => ({ path: "standalone-components.css", namespace: "components" }));
        build.onLoad({ filter: /.*/, namespace: "components" }, () => {
          const directory = path.resolve(root, "../DotBlaze.Panel/assets/css");
          const files = ["20-page.css", "30-forms.css", "35-schemas.css", "40-tables.css", "50-infolists.css", "60-widgets.css", "80-actions.css"].map(name => path.join(directory, name));
          const defaults = path.join(directory, "components.css");
          return { contents: readFileSync(defaults, "utf8") + "\n@scope (.db-components) {\n" + files.map(file => readFileSync(file, "utf8")).join("\n") + "\n}", loader: "css", watchFiles: [defaults, ...files] };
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
