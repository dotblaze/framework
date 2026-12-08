import { run } from "../actions.js";
import { directives } from "./shared.js";

export function mountIntersect(component, el, state) {
  for (const d of directives(el, "live:intersect")) {
    const threshold = d.mods.includes("full") ? 1 : d.mods.includes("half") ? 0.5 : 0;
    let previous = false;
    const observer = new IntersectionObserver(entries => {
      for (const entry of entries) {
        const visible = entry.isIntersecting && entry.intersectionRatio >= threshold;
        if (visible === previous) continue;
        previous = visible;
        if (visible === !d.mods.includes("leave")) {
          run(component, d.value, null, null, el);
          if (d.mods.includes("once")) { observer.disconnect(); break; }
        }
      }
    }, { threshold });
    observer.observe(el);
    state.cleanups.push(() => observer.disconnect());
  }
}
