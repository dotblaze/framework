import { run } from "../actions.js";

export function mountInit(component, el, state) {
  const initial = el.getAttribute("live:init");
  if (initial) queueMicrotask(() => { if (!component.destroyed && el.isConnected && component.mounts.get(el) === state) run(component, initial, null, null, el); });
}
