export const $ = (root, selector) => root.querySelector(selector);
export const all = (root, selector) => [...root.querySelectorAll(selector)];
export const emit = input => { input.dispatchEvent(new Event('input', { bubbles: true })); input.dispatchEvent(new Event('change', { bubbles: true })); };
export const blocked = input => input.disabled || input.readOnly || input.hasAttribute('readonly');
export const button = (label, action) => { const el = document.createElement('button'); el.type = 'button'; el.textContent = label; if (action) el.addEventListener('click', action); return el; };
export const openers = new WeakMap();
export const mounts = new Map();
