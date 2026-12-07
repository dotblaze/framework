import { all } from "./shared.js";

export function tabs(root, chosen, focus = false) {
  const tabs = all(root, '[role=tab]').filter(el => el.closest('[data-ui-tabs]') === root);
  const active = chosen || tabs.find(el => el.getAttribute('aria-selected') === 'true' && !el.disabled) || tabs.find(el => !el.disabled);
  for (const tab of tabs) {
    const selected = tab === active;
    tab.tabIndex = selected ? 0 : -1; tab.setAttribute('aria-selected', String(selected));
    const panel = document.getElementById(tab.getAttribute('aria-controls'));
    if (panel && root.contains(panel)) { panel.hidden = !selected; panel.tabIndex = 0; }
  }
  if (focus) active?.focus();
}
