import { $, openers } from "./shared.js";

export function focusBack(element) { const opener = openers.get(element); if (opener?.isConnected) opener.focus(); }
export function closeContext(root, restore = true) {
  $(root, '.ui-context-panel').hidden = true;
  $(root, '[data-ui-context-trigger]').setAttribute('aria-expanded', 'false');
  if (restore) focusBack(root);
}
export function showContext(root, opener) {
  openers.set(root, opener);
  $(root, '.ui-context-panel').hidden = false;
  $(root, '[data-ui-context-trigger]').setAttribute('aria-expanded', 'true');
  $(root, '.ui-context-panel button:not(:disabled), .ui-context-panel a[href]')?.focus();
}
