// "live:model.live.debounce.500ms" -> { name: "live:model", mods: ["live", "debounce", "500ms"] }
export const directives = (el, prefix) => el.getAttributeNames()
  .filter(n => n === prefix || n.startsWith(prefix + "."))
  .map(n => ({ attr: n, name: prefix, mods: n.slice(prefix.length + 1).split(".").filter(Boolean), value: el.getAttribute(n) }));

export const duration = (mods, fallback) => {
  const m = mods.find(x => /^\d+(ms|s)$/.test(x));
  return m ? (m.endsWith("ms") ? parseInt(m) : parseInt(m) * 1000) : fallback;
};

export const elementsOf = (component, selector) => component.ownElements().filter(el => el.matches(selector));

const stateStyles = new WeakMap();
export function toggleState(el, d, on) {
  let states = stateStyles.get(el);
  if (!states) stateStyles.set(el, states = new Map());
  if (!states.has(d.attr)) states.set(d.attr, {
    display: el.style.display, classes: (d.value ?? "").split(/\s+/).filter(Boolean).filter(c => el.classList.contains(c)),
    attribute: el.getAttribute(d.value || "disabled"),
  });
  const initial = states.get(d.attr);
  if (d.mods[0] === "class") for (const c of (d.value ?? "").split(/\s+/).filter(Boolean))
    el.classList.toggle(c, on ? !d.mods.includes("remove") : initial.classes.includes(c));
  else if (d.mods[0] === "attr") {
    const name = d.value || "disabled";
    if (on) el.setAttribute(name, name);
    else if (initial.attribute === null) el.removeAttribute(name); else el.setAttribute(name, initial.attribute);
  } else el.style.display = (d.mods.includes("remove") ? !on : on) ? initial.display : "none";
}
