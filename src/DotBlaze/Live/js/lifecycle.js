import { dispatch } from "./events.js";
import { components } from "./store.js";
import { init } from "./component.js";
import { hook } from "./hooks.js";
import { currentLinks } from "./directives/live-current.js";
import { onEvent } from "./directives/live-on.js";
import { onModel } from "./directives/live-model.js";
import { magic } from "./$live.js";

export const Live = window.Live = {
  dispatch,
  find: (id) => components.get(id),
  all: () => [...components.values()],
  init,
  hook,
};

document.addEventListener("alpine:initialized", () => {
  for (const component of components.values()) for (const [template, nodes] of component.teleports)
    for (const node of nodes) if (node.nodeType === 1) { delete node._x_ignore; Alpine.addScopeToNode(node, {}, template); Alpine.initTree(node); }
});
document.addEventListener("live:navigated", currentLinks);
window.addEventListener("popstate", currentLinks);
new MutationObserver(() => {
  for (const component of components.values()) {
    if (!component.el.isConnected) component.destroy();
    else for (const el of component.mounts.keys()) if (!el.isConnected) component.discard(el);
  }
}).observe(document.documentElement, { childList: true, subtree: true });

for (const type of ["online", "offline"]) window.addEventListener(type, () => { for (const c of components.values()) c.refreshStates(); });
for (const type of ["click", "submit", "keydown", "dblclick"]) document.addEventListener(type, e => onEvent(type, e));
for (const type of ["input", "change", "focusout"]) document.addEventListener(type, e => onModel(type, e));

if (window.Alpine) magic(window.Alpine); else document.addEventListener("alpine:init", () => magic(window.Alpine));

document.dispatchEvent(new CustomEvent("live:init"));
if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", () => init(document.body));
else init(document.body);
