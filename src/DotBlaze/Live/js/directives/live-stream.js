import { directives } from "./shared.js";

export function applyStream(component, frame, init) {
  if (component.destroyed) return;
  for (const el of component.ownElements()) for (const d of directives(el, "live:stream")) {
    if (d.value !== frame.target) continue;
    component.streamed.add(el);
    const replace = frame.replace || d.mods.includes("replace");
    const mutate = () => {
      if (replace) { for (const child of [...el.children]) component.discardTree(child); el.replaceChildren(); }
      if (frame.html) el.insertAdjacentHTML("beforeend", frame.content ?? "");
      else el.append(document.createTextNode(frame.content ?? ""));
      init(el);
      window.Alpine?.initTree(el);
    };
    if (window.Alpine) Alpine.mutateDom(mutate); else mutate();
  }
  component.refresh();
}
