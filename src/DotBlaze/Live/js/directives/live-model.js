import { islandContext } from "./live-island.js";
import { directives, duration } from "./shared.js";
import { ownerOf, components } from "../store.js";
import { upload } from "../features/uploads.js";

function readValue(el, current) {
  if (el.type === "checkbox") {
    if (!Array.isArray(current)) return el.checked;
    const values = current.filter(value => String(value) !== el.value);
    return el.checked ? [...values, el.value] : values;
  }
  if (el.type === "radio") return el.checked ? el.value : undefined;
  if (el.tagName === "SELECT" && el.multiple) return [...el.selectedOptions].map(o => o.value);
  return el.value;
}

function writeValue(el, value) {
  if (value === undefined || el.type === "file") return;
  if (el.type === "checkbox") el.checked = Array.isArray(value) ? value.some(v => String(v) === el.value) : !!value;
  else if (el.type === "radio") el.checked = String(value) === el.value;
  else if (el.tagName === "SELECT" && el.multiple) for (const o of el.options) o.selected = (value ?? []).map(String).includes(o.value);
  else el.value = value ?? "";
}

export function syncModel(component, el) {
  const model = directives(el, "live:model")[0];
  if (model && el !== document.activeElement) writeValue(el, component.get(model.value));
}

export async function onModel(type, event) {
  const el = event.target;
  if (!(el instanceof Element)) return;
  const model = directives(el, "live:model")[0];
  const owner = ownerOf(el);
  const component = owner && components.get(owner.getAttribute("live:id"));
  if (!model || !component) return;
  const name = model.value;

  if (el.type === "file") {
    if (type !== "change") return;
    return upload(component, name, el);
  }
  const value = readValue(el, component.get(name));
  if (value === undefined) return;

  const live = model.mods.includes("live"), blur = model.mods.includes("blur"), change = model.mods.includes("change") || model.mods.includes("lazy");
  if (type === "input" || type === "change") component.set(name, value);
  if (live && type === "input") {
    clearTimeout(component.debounces[name]);
    component.debounces[name] = setTimeout(() => component.commit([], islandContext(component, el)), duration(model.mods, 150));
  } else if ((blur && type === "focusout") || (change && type === "change") || (live && type === "change" && el.tagName === "SELECT")) {
    component.set(name, value);   // leaving a field sends its value even if unchanged, so its Updated hook (validation) runs
    component.commit([], islandContext(component, el));
  }
}
