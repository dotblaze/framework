import { directives } from "./shared.js";

export function resetLoading(el) {
  for (const d of directives(el, "live:loading")) {
    if (d.mods.length === 0 || ["flex", "inline", "inline-block", "block", "grid", "table"].includes(d.mods[0])) el.style.display = "none";
  }
}

export function loading(component, on, targets, form) {
  const undo = [];
  for (const el of component.ownElements()) {
    const scope = el.getAttribute("live:target");
    if (scope && !scope.split(",").map(s => s.trim()).some(t => targets.includes(t.replace(/\(.*$/, "")))) continue;
    for (const d of directives(el, "live:loading")) {
      if (d.mods[0] === "class") {
        const classes = (d.value ?? "").split(" ").filter(Boolean);
        const remove = d.mods[1] === "remove";
        el.classList[remove ? "remove" : "add"](...classes);
        undo.push(() => el.classList[remove ? "add" : "remove"](...classes));
      } else if (d.mods[0] === "attr") {
        const name = d.value || "disabled";
        el.setAttribute(name, name);
        undo.push(() => el.removeAttribute(name));
      } else if (d.mods[0] === "remove") {
        const old = el.style.display;
        el.style.display = "none";
        undo.push(() => { el.style.display = old; });
      } else {
        el.style.display = ["flex", "inline", "inline-block", "block", "grid", "table"].includes(d.mods[0]) ? d.mods[0] : "";
        undo.push(() => { el.style.display = "none"; });
      }
    }
  }
  // Like Livewire: a submitting form's buttons are disabled until the response.
  if (form) for (const b of form.querySelectorAll("button, [type=submit]")) if (!b.disabled) { b.disabled = true; undo.push(() => { b.disabled = false; }); }
  return () => undo.forEach(f => f());
}
