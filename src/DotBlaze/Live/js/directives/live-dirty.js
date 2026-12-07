import { directives, toggleState } from "./shared.js";

export function refreshDirty(component, el) {
  const targets = el.getAttribute("live:target")?.split(",").map(s => s.trim());
  const dirty = targets ? targets.some(name => component.dirty(name)) : component.dirty();
  for (const d of directives(el, "live:dirty")) toggleState(el, d, dirty);
}
