import { directives } from "./shared.js";

export function currentLinks() {
  for (const el of document.querySelectorAll("a")) for (const d of directives(el, "live:current")) {
    const url = new URL(el.href, location.href), path = url.pathname.replace(/\/$/, "") || "/";
    const here = location.pathname.replace(/\/$/, "") || "/";
    const active = url.origin === location.origin && (here === path || !d.mods.includes("exact") && path !== "/" && here.startsWith(path + "/"));
    for (const name of (d.value || "active").split(/\s+/).filter(Boolean)) el.classList.toggle(name, active);
  }
}
