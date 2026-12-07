import { $, all } from "./shared.js";

export function command(root) {
  const term = $(root, '[data-ui-command-search]').value.toLocaleLowerCase().trim();
  const items = all(root, '[data-ui-command-item]');
  items.forEach(el => { el.hidden = !el.textContent.toLocaleLowerCase().includes(term); });
  $(root, '[data-ui-command-empty]').hidden = items.some(el => !el.hidden);
}
