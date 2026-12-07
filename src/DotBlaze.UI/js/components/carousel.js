import { $, all, mounts } from "./shared.js";

export function carousel(root, step = 0) {
  const slides = [...$(root, '[data-ui-slides]').children];
  const state = mounts.get(root);
  state.index = slides.length ? ((state.index || 0) + step + slides.length) % slides.length : 0;
  slides.forEach((slide, i) => { slide.hidden = i !== state.index; slide.setAttribute('role', 'group'); slide.setAttribute('aria-roledescription', 'slide'); slide.setAttribute('aria-label', `${i + 1} of ${slides.length}`); });
  $(root, '[data-ui-slide-status]').textContent = slides.length ? `${state.index + 1} / ${slides.length}` : 'No slides';
  all(root, '[data-ui-slide]').forEach(el => { el.disabled = slides.length < 2; });
}
