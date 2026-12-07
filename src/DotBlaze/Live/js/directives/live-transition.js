import { directives, duration } from "./shared.js";

export const transitions = new WeakMap();
export function cancelTransition(el) {
  const state = transitions.get(el);
  if (state) { clearTimeout(state.timer); state.animation.cancel(); transitions.delete(el); }
}
export function transition(el, enter, done = () => {}) {
  cancelTransition(el);
  const d = directives(el, "live:transition")[0];
  if (!d || !el.animate || matchMedia("(prefers-reduced-motion: reduce)").matches || d.mods.includes(enter ? "out" : "in")) { done(); return; }
  const hidden = d.mods.includes("opacity") ? { opacity: 0 } : { opacity: 0, transform: "scale(.95)" };
  const shown = d.mods.includes("opacity") ? { opacity: 1 } : { opacity: 1, transform: "scale(1)" };
  const ms = duration(d.mods, 150), animation = el.animate(enter ? [hidden, shown] : [shown, hidden], { duration: ms, easing: "ease", fill: "both" });
  const state = { animation };
  const finish = () => {
    if (transitions.get(el) !== state) return;
    clearTimeout(state.timer);
    transitions.delete(el);
    animation.cancel();
    done();
  };
  state.timer = setTimeout(finish, ms + 50);
  transitions.set(el, state);
  animation.finished.then(finish, () => {});
}
