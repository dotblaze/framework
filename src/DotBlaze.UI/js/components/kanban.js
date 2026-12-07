import { $, all, button, emit } from "./shared.js";

export function board(root, notify = false) {
  const columns = all(root, '[data-ui-column]').filter(el => el.closest('[data-ui-kanban]') === root);
  const result = Object.create(null), seen = new Set();
  for (const column of columns) {
    const key = column.dataset.uiColumn;
    if (!key || Object.hasOwn(result, key)) throw new Error('Kanban columns need unique IDs');
    result[key] = [];
    const cards = [...column.children].filter(el => el.hasAttribute('data-ui-card'));
    for (const [index, card] of cards.entries()) {
      const id = card.dataset.uiCard;
      if (!id || seen.has(id)) throw new Error('Kanban cards need unique IDs');
      seen.add(id); result[key].push(id);
      let controls = $(card, '[data-ui-card-controls]');
      if (!controls) { controls = document.createElement('div'); controls.dataset.uiCardControls = ''; card.append(controls); }
      controls.replaceChildren();
      const title = [...card.children].find(el => !el.hasAttribute('data-ui-drag-handle') && !el.hasAttribute('data-ui-card-controls'))?.textContent || id;
      for (const [label, move, disabled] of [['Previous column', 'left', columns.indexOf(column) === 0], ['Next column', 'right', columns.indexOf(column) === columns.length - 1], ['Move up', 'up', index === 0], ['Move down', 'down', index === cards.length - 1]]) {
        const control = button(label); control.dataset.uiCardMove = move; control.disabled = disabled; control.setAttribute('aria-label', `${label}: ${title}`); controls.append(control);
      }
    }
  }
  const field = $(root, '[data-ui-kanban-state]'); field.value = JSON.stringify(result);
  if (notify) { emit(field); root.dispatchEvent(new CustomEvent('ui:kanban-change', { bubbles: true, detail: result })); }
}
export function moveCard(control) {
  const card = control.closest('[data-ui-card]'), column = card.closest('[data-ui-column]'), root = card.closest('[data-ui-kanban]');
  const columns = all(root, '[data-ui-column]'), cards = [...column.children].filter(el => el.hasAttribute('data-ui-card'));
  const direction = control.dataset.uiCardMove;
  if (direction === 'left' || direction === 'right') columns[columns.indexOf(column) + (direction === 'left' ? -1 : 1)]?.append(card);
  else { const other = cards[cards.indexOf(card) + (direction === 'up' ? -1 : 1)]; if (other) column.insertBefore(card, direction === 'up' ? other : other.nextSibling); }
  board(root, true);
  $(root, '[data-ui-kanban-status]').textContent = `Moved ${card.dataset.uiCard} to ${card.closest('[data-ui-column]').getAttribute('aria-label') || card.closest('[data-ui-column]').dataset.uiColumn}`;
  $(card, 'button:not(:disabled)')?.focus();
}
