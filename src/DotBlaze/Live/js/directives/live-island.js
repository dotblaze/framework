import { directives } from "./shared.js";
import { ownerOf } from "../store.js";

export function islandContext(component, el) {
  if (!el || ownerOf(el) !== component.el) return {};
  const target = directives(el, "live:island")[0];
  if (target) return { island: { name: target.value, mode: target.mods.includes("append") ? "append" : target.mods.includes("prepend") ? "prepend" : "replace" } };
  const island = el.closest('[live\\:island-id]');
  return island && ownerOf(island) === component.el ? { island: { id: island.getAttribute("live:island-id") } } : {};
}

export function mountIsland(component, el, state) {
  const loading = el.getAttribute("live:island-load");
  if (!loading) return;
  const load = () => {
    if (!component.destroyed && el.isConnected && el.hasAttribute("live:island-load")) {
      el.removeAttribute("live:island-load");
      component.commit([{ method: "$refresh" }], islandContext(component, el));
    }
  };
  if (loading === "defer") queueMicrotask(load);
  else {
    const observer = new IntersectionObserver(entries => {
      if (entries.some(e => e.isIntersecting)) { observer.disconnect(); load(); }
    });
    observer.observe(el);
    state.cleanups.push(() => observer.disconnect());
  }
}

export function patchIslands(component, patches, init) {
  for (const patch of patches ?? []) {
    const el = component.ownElements().find(el => el.getAttribute("live:island-id") === patch.id);
    if (!el) continue;
    if (patch.mode === "append" || patch.mode === "prepend") {
      const template = document.createElement("template");
      template.innerHTML = patch.html;
      const nodes = [...template.content.firstElementChild.childNodes];
      if (patch.mode === "append") el.append(...nodes); else el.prepend(...nodes);
      el.removeAttribute("live:island-load");
      for (const node of nodes) if (node.nodeType === 1) { init(node); window.Alpine?.initTree(node); }
    } else component.morph(patch.html, el);
  }
  if (patches?.length) component.refresh();
}
