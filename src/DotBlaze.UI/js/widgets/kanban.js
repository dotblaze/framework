import { states, all, destroy } from "./shared.js";

export function board(root) {
  if (!window.Sortable) throw new Error('Kanban requires sortable.js');
  const columns = all(root, '[data-ui-column]').filter(el => el.closest('[data-ui-kanban]') === root);
  let state = states.get(root);
  if (state && (state.columns.length !== columns.length || state.columns.some((el, i) => el !== columns[i]))) { destroy(root); state = null; }
  if (!state) {
    const sortables = columns.map(column => new Sortable(column, {
      group: { name: 'ui-board-' + crypto.randomUUID(), pull: true, put: (_to, from) => root.contains(from.el) },
      draggable: '[data-ui-card]', handle: '[data-ui-drag-handle]', animation: 150,
      onEnd: event => { window.DotBlazeUI?.syncBoard(root, true); const status = root.querySelector('[data-ui-kanban-status]'); if (status) status.textContent = `Moved ${event.item.dataset.uiCard} to ${event.to.getAttribute('aria-label') || event.to.dataset.uiColumn}`; },
    }));
    state = { kind: 'board', columns, sortables, cleanup: () => sortables.forEach(s => s.destroy()) }; states.set(root, state);
  }
  for (const card of all(root, '[data-ui-card]')) if (!card.querySelector('[data-ui-drag-handle]')) {
    const handle = document.createElement('span'); handle.dataset.uiDragHandle = ''; handle.className = 'ui-drag-handle'; handle.textContent = '⠿'; handle.setAttribute('aria-hidden', 'true'); handle.title = 'Drag to move; keyboard controls are below'; card.prepend(handle);
  }
}
