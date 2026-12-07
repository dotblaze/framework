import { elementsOf } from "./shared.js";

export function uncloak(component) {
  for (const el of elementsOf(component, "[live\\:cloak]")) el.removeAttribute("live:cloak");
}
