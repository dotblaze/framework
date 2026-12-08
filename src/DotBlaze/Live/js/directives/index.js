import { mountIsland } from "./live-island.js";
import { cancelTransition } from "./live-transition.js";
import { mountTeleport } from "./live-teleport.js";
import { mountInit } from "./live-init.js";
import { mountIntersect } from "./live-intersect.js";
import { sortable } from "./live-sort.js";
import { ownerOf } from "../store.js";
import { uncloak } from "./live-cloak.js";
import { syncModel } from "./live-model.js";
import { resetLoading } from "./live-loading.js";
import { restartPolls } from "./live-poll.js";
import { refreshDirty } from "./live-dirty.js";
import { refreshOffline } from "./live-offline.js";
import { refreshText } from "./live-text.js";
import { refreshBindings } from "./live-bind.js";
import { refreshShow } from "./live-show.js";
import { currentLinks } from "./live-current.js";

export function mountDirectives(component, el, init) {
  if (component.mounts.has(el)) return;
  const state = { cleanups: [] };
  component.mounts.set(el, state);
  state.cleanups.push(() => cancelTransition(el));
  if (el.tagName === "TEMPLATE" && el.hasAttribute("live:teleport")) {
    if (!mountTeleport(component, el, state, init)) return;
  }
  mountIsland(component, el, state);
  mountInit(component, el, state);
  mountIntersect(component, el, state);
  if (el.hasAttribute("live:sort")) state.cleanups.push(sortable(component, el));
}

export function refreshDirectives(component) {
  if (component.destroyed) return;
  for (const el of component.mounts.keys()) if (!el.isConnected || ownerOf(el) !== component.el) component.discard(el);
  for (const el of component.ownElements()) component.mount(el);
  // Teleported nodes are owned here but live outside the component's DOM tree.
  for (const el of component.ownElements()) component.mount(el);
  uncloak(component);
  for (const el of component.ownElements()) {
    syncModel(component, el);
    resetLoading(el);
  }
  restartPolls(component);
  component.refreshStates();
}

export function refreshStates(component) {
  if (!component.data || component.destroyed) return;
  for (const el of component.ownElements()) {
    refreshDirty(component, el);
    refreshOffline(el);
    refreshText(component, el);
    refreshBindings(component, el);
    refreshShow(component, el);
  }
  currentLinks();
}
