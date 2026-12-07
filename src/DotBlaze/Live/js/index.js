import Alpine from "alpinejs";
import { Live } from "./lifecycle.js";
import "./features/navigate.js";
import { installPlugins } from "./plugins/index.js";

function startAlpine() {
  if (window.Alpine) return;
  window.Alpine = Alpine;
  installPlugins(Alpine);
  Alpine.start();
}

if (document.readyState === "complete") startAlpine();
else {
  document.addEventListener("DOMContentLoaded", startAlpine, { once: true });
  // A dynamic import can finish after DOMContentLoaded while images are still loading.
  window.addEventListener("load", startAlpine, { once: true });
}

export { Live, Alpine };
