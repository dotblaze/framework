import { equal } from "../utils/properties.js";

let currentUrl = new URL(location.href);

// pushState and replaceState do not emit popstate. Track Live's writes too.
export function rememberUrl() {
  const previous = currentUrl;
  currentUrl = new URL(location.href);
  return previous;
}

export function syncUrl(component) {
  const url = new URL(location.href);
  let push = false;
  for (const [property, config] of Object.entries(component.memo.url ?? {})) {
    const value = component.data[property];
    const next = equal(value, config.defaultValue) || value == null ? null : String(value);
    if (url.searchParams.get(config.name) === next) continue;
    if (next === null) url.searchParams.delete(config.name); else url.searchParams.set(config.name, next);
    push ||= config.history;
  }
  if (url.href !== location.href) {
    history[push ? "pushState" : "replaceState"](history.state, "", url);
    rememberUrl();
  }
}

export function restoreUrl(component) {
  const query = new URL(location.href).searchParams;
  for (const [property, config] of Object.entries(component.memo.url ?? {})) {
    const raw = query.get(config.name);
    const value = raw === null ? config.defaultValue : config.type === "boolean" ? raw.toLowerCase() === "true" :
      config.type === "number" ? Number(raw) : raw;
    component.set(property, value);
  }
  if (Object.keys(component.memo.url ?? {}).length) return component.commit([], { fromHistory: true });
}
