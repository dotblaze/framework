import { teleported } from "../store.js";

export function mountTeleport(component, el, state, init) {
  let target;
  try { target = document.querySelector(el.getAttribute("live:teleport")); } catch {}
  if (!target) { console.error("[live] Teleport target not found", el.getAttribute("live:teleport")); return false; }
  const fragment = el.content.cloneNode(true), nodes = [...fragment.childNodes];
  for (const node of nodes) if (node.nodeType === 1) {
    teleported.set(node, component.el);
    node._x_teleportBack = el;
    // Source x-data must initialize before a target that precedes it in document order.
    node._x_ignore = true;
  }
  component.teleports.set(el, nodes);
  const insert = () => {
    target.append(fragment);
    for (const node of nodes) if (node.nodeType === 1) {
      init(node);
      queueMicrotask(() => {
        if (node.isConnected && window.Alpine) { delete node._x_ignore; Alpine.addScopeToNode(node, {}, el); Alpine.initTree(node); }
      });
    }
  };
  if (window.Alpine) Alpine.mutateDom(insert); else insert();
  state.cleanups.push(() => {
    component.teleports.delete(el);
    for (const node of nodes) {
      if (node.nodeType === 1) { component.discardTree(node); teleported.delete(node); }
      node.remove();
    }
  });
  return true;
}

export function updateTeleport(component, from, to) {
  if (from.tagName === "TEMPLATE" && from.hasAttribute("live:teleport") && (from.innerHTML !== to.innerHTML || from.getAttribute("live:teleport") !== to.getAttribute("live:teleport"))) {
    for (const cleanup of component.mounts.get(from)?.cleanups ?? []) cleanup();
    component.mounts.delete(from);
    from.innerHTML = to.innerHTML;
  }
}
