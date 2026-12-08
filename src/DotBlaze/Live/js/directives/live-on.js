import { ownerOf, components } from "../store.js";
import { directives } from "./shared.js";
import { confirmed } from "./live-confirm.js";
import { run } from "../actions.js";

const keys = { enter: "Enter", escape: "Escape", esc: "Escape", tab: "Tab", space: " ", up: "ArrowUp", down: "ArrowDown", left: "ArrowLeft", right: "ArrowRight" };

export function onEvent(type, event) {
  for (let el = event.target; el && el.nodeType === 1; el = el._x_teleportBack?.parentElement ?? el.parentElement) {
    const owner = ownerOf(el);
    const component = owner && components.get(owner.getAttribute("live:id"));
    if (!component) continue;
    for (const d of directives(el, "live:" + type)) {
      if (type === "keydown" && d.mods.length && !d.mods.some(k => (keys[k] ?? k) === event.key)) continue;
      if (d.mods.includes("prevent") || type === "submit") event.preventDefault();
      if (d.mods.includes("stop")) event.stopPropagation();
      if (d.mods.includes("self") && event.target !== el) continue;
      if (!confirmed(el)) { event.preventDefault(); return; }
      run(component, d.value, event, type === "submit" ? el : null, el);
    }
  }
}
