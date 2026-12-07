import { directives, toggleState } from "./shared.js";

export function refreshOffline(el) {
  for (const d of directives(el, "live:offline")) toggleState(el, d, !navigator.onLine);
}
