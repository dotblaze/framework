import { components } from "./store.js";

export function dispatch(name, data = null, to = null) {
  window.dispatchEvent(new CustomEvent(name, { detail: data }));
  for (const c of components.values()) {
    if (!(c.memo.listeners ?? []).includes(name)) continue;
    if (to && to !== c.memo.name && to !== "@" + c.id) continue;
    c.commit([{ method: "__dispatch", params: [name, data] }]);
  }
}
