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
    sampleFiles.push(["DotBlaze.UI/assets/ui.widgets.css", "css"]);
  }
  const options = {
    absWorkingDir: root, outdir: "..", entryPoints,
    bundle: true, minify: true, platform: "browser", format,
    banner: { js: "/*!\n" + notices.replaceAll("*/", "* /").replaceAll("\r\n", "\n") + "\n*/" },
    plugins: [{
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
