export const states = new Map();
export const all = (el, sel) => [...el.querySelectorAll(sel)];
export const emit = el => { el.dispatchEvent(new Event('input', { bubbles: true })); el.dispatchEvent(new Event('change', { bubbles: true })); };
export const blocked = el => el.disabled || el.readOnly;
export function destroy(root) { const state = states.get(root); if (!state) return; states.delete(root); state.cleanup(); }
