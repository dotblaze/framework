import { transition, transitions } from "./live-transition.js";

export function refreshShow(component, el) {
  if (el.hasAttribute("live:show")) {
    const visible = !!component.evaluate(el.getAttribute("live:show")), state = component.mounts.get(el);
    if (state && visible !== state.visible) {
      state.display ??= el.style.display === "none" ? "" : el.style.display;
      const mounted = state.visible !== undefined;
      state.visible = visible;
      if (visible) el.style.display = state.display;
      if (mounted) transition(el, visible, () => { if (!visible) el.style.display = "none"; });
      else if (!visible) el.style.display = "none";
    } else if (!visible && !transitions.has(el)) el.style.display = "none";
  }
}
