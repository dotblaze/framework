import { build, context } from "esbuild";
import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";

const license = readFileSync(new URL("../node_modules/morphdom/LICENSE", import.meta.url), "utf8").trim();
const notices = [
  "DotBlaze Live | MIT License",
  "Alpine.js: Copyright (c) 2019-2025 Caleb Porzio and contributors",
  "Vue: Copyright (c) 2018-present Yuxi (Evan) You and Vue contributors",
  license,
].join("\n");

const watch = process.argv.includes("--watch");
for (const csp of [false, true]) {
  for (const format of ["iife", "esm"]) {
    const filename = ["live", csp && "csp", format === "esm" && "esm", "js"].filter(Boolean).join(".");
    const options = {
      absWorkingDir: fileURLToPath(new URL("../", import.meta.url)),
      entryPoints: ["js/index.js"], outfile: "Assets/" + filename,
      bundle: true, minify: true, platform: "browser", format,
      legalComments: "inline",
      alias: csp ? { alpinejs: "@alpinejs/csp" } : {},
      define: { CSP_BUILD: String(csp) },
      banner: { js: `/*! ${notices} */` },
    };
    if (watch) await (await context(options)).watch();
    else await build(options);
  }
}
