(() => {
  if (window.DotBlazeUI) return;
  const $ = (root, selector) => root.querySelector(selector);
  const all = (root, selector) => [...root.querySelectorAll(selector)];
  const emit = input => { input.dispatchEvent(new Event('input', { bubbles: true })); input.dispatchEvent(new Event('change', { bubbles: true })); };
  const blocked = input => input.disabled || input.readOnly || input.hasAttribute('readonly');
  const button = (label, action) => { const el = document.createElement('button'); el.type = 'button'; el.textContent = label; if (action) el.addEventListener('click', action); return el; };
  const openers = new WeakMap();
  const mounts = new Map();
  function focusBack(element) { const opener = openers.get(element); if (opener?.isConnected) opener.focus(); }
  function closeContext(root, restore = true) {
    $(root, '.ui-context-panel').hidden = true;
    $(root, '[data-ui-context-trigger]').setAttribute('aria-expanded', 'false');
    if (restore) focusBack(root);
  }
  function showContext(root, opener) {
    openers.set(root, opener);
    $(root, '.ui-context-panel').hidden = false;
    $(root, '[data-ui-context-trigger]').setAttribute('aria-expanded', 'true');
    $(root, '.ui-context-panel button:not(:disabled), .ui-context-panel a[href]')?.focus();
  }
  function tabs(root, chosen, focus = false) {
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
  function carousel(root, step = 0) {
    const slides = [...$(root, '[data-ui-slides]').children];
    const state = mounts.get(root);
    state.index = slides.length ? ((state.index || 0) + step + slides.length) % slides.length : 0;
    slides.forEach((slide, i) => { slide.hidden = i !== state.index; slide.setAttribute('role', 'group'); slide.setAttribute('aria-roledescription', 'slide'); slide.setAttribute('aria-label', `${i + 1} of ${slides.length}`); });
    $(root, '[data-ui-slide-status]').textContent = slides.length ? `${state.index + 1} / ${slides.length}` : 'No slides';
    all(root, '[data-ui-slide]').forEach(el => { el.disabled = slides.length < 2; });
  }
  function command(root) {
    const term = $(root, '[data-ui-command-search]').value.toLocaleLowerCase().trim();
    const items = all(root, '[data-ui-command-item]');
    items.forEach(el => { el.hidden = !el.textContent.toLocaleLowerCase().includes(term); });
    $(root, '[data-ui-command-empty]').hidden = items.some(el => !el.hidden);
  }
  function pills(root) {
    const input = $(root, 'select'), target = $(root, '[data-ui-pills]');
    target.replaceChildren();
    [...input.selectedOptions].forEach(option => {
      const chip = document.createElement('span'); chip.className = 'ui-pill';
      const text = document.createElement('span'); text.textContent = option.textContent; chip.append(text);
      const remove = button('×', () => { if (blocked(input)) return; option.selected = false; emit(input); pills(root); $(root, '[data-ui-pill-input]').focus(); });
      remove.setAttribute('aria-label', `Remove ${option.textContent}`); remove.disabled = blocked(input); chip.append(remove); target.append(chip);
    });
    $(root, '[data-ui-pill-input]').disabled = blocked(input); $(root, '[data-ui-pill-add]').disabled = blocked(input);
    // Keep the select in the form and Live state, but remove its duplicate visible UI after enhancement.
    input.hidden = true;
    $(root, '[data-ui-pill-input]').setAttribute('aria-label', input.labels?.[0]?.textContent || input.getAttribute('aria-label') || 'Add a tag');
  }
  function addPill(root) {
    const select = $(root, 'select'), input = $(root, '[data-ui-pill-input]'), value = input.value.trim();
    if (!value || blocked(select)) return;
    let option = [...select.options].find(o => o.value === value);
    if (!option) { option = new Option(value, value); select.add(option); }
    if (option.disabled) return;
    option.selected = true; input.value = ''; emit(select); pills(root); input.focus();
  }
  function board(root, notify = false) {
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
  function moveCard(control) {
    const card = control.closest('[data-ui-card]'), column = card.closest('[data-ui-column]'), root = card.closest('[data-ui-kanban]');
    const columns = all(root, '[data-ui-column]'), cards = [...column.children].filter(el => el.hasAttribute('data-ui-card'));
    const direction = control.dataset.uiCardMove;
    if (direction === 'left' || direction === 'right') columns[columns.indexOf(column) + (direction === 'left' ? -1 : 1)]?.append(card);
    else { const other = cards[cards.indexOf(card) + (direction === 'up' ? -1 : 1)]; if (other) column.insertBefore(card, direction === 'up' ? other : other.nextSibling); }
    board(root, true);
    $(root, '[data-ui-kanban-status]').textContent = `Moved ${card.dataset.uiCard} to ${card.closest('[data-ui-column]').getAttribute('aria-label') || card.closest('[data-ui-column]').dataset.uiColumn}`;
    $(card, 'button:not(:disabled)')?.focus();
  }
  const selectors = '[data-ui-tabs],[data-ui-carousel],[data-ui-pillbox],[data-ui-kanban],[data-ui-command]';
  function init(root = document) {
    for (const el of (root.matches?.(selectors) ? [root, ...all(root, selectors)] : all(root, selectors))) {
      if (!mounts.has(el)) mounts.set(el, {});
      if (el.hasAttribute('data-ui-tabs')) tabs(el);
      if (el.hasAttribute('data-ui-carousel')) carousel(el);
      if (el.hasAttribute('data-ui-pillbox')) pills(el);
      if (el.hasAttribute('data-ui-kanban')) board(el);
      if (el.hasAttribute('data-ui-command')) command(el);
    }
    for (const el of mounts.keys()) if (!el.isConnected) mounts.delete(el);
  }
  window.DotBlazeUI = { init, syncBoard: board, toast(id, text) {
    const el = document.getElementById(id); if (!el?.hasAttribute('data-ui-toast')) return;
    if (text !== undefined) $(el, 'span').textContent = String(text);
    el.hidden = false;
  } };
  document.addEventListener('click', event => {
    const target = event.target.closest?.('button,a,summary,[data-ui-open],[data-ui-toast-show]');
    for (const root of all(document, '[data-ui-dropdown][open]')) if (!root.contains(event.target)) root.open = false;
    for (const root of all(document, '[data-ui-context]')) if (!root.contains(event.target)) closeContext(root, false);
    if (!target || target.disabled) return;
    if (target.hasAttribute('data-ui-open')) {
      const dialog = document.getElementById(target.dataset.uiOpen);
      if (dialog?.matches('dialog[data-ui-modal]')) { openers.set(dialog, target); dialog.showModal(); }
    }
    if (target.hasAttribute('data-ui-close')) target.closest('dialog')?.close();
    if (target.hasAttribute('data-ui-toast-show')) DotBlazeUI.toast(target.dataset.uiToastShow);
    if (target.hasAttribute('data-ui-toast-close')) { target.closest('[data-ui-toast]').hidden = true; }
    if (target.hasAttribute('data-ui-context-trigger')) showContext(target.closest('[data-ui-context]'), target);
    if (target.matches('[role=tab]')) { const root = target.closest('[data-ui-tabs]'); if (root) tabs(root, target, true); }
    if (target.hasAttribute('data-ui-slide')) carousel(target.closest('[data-ui-carousel]'), Number(target.dataset.uiSlide));
    if (target.hasAttribute('data-ui-pill-add')) addPill(target.closest('[data-ui-pillbox]'));
    if (target.hasAttribute('data-ui-card-move')) moveCard(target);
  });
  document.addEventListener('close', event => { if (event.target.matches?.('dialog[data-ui-modal]')) focusBack(event.target); }, true);
  document.addEventListener('contextmenu', event => { const root = event.target.closest('[data-ui-context]'); if (root) { event.preventDefault(); showContext(root, root); } });
  document.addEventListener('input', event => { const root = event.target.closest('[data-ui-command]'); if (root && event.target.hasAttribute('data-ui-command-search')) command(root); });
  document.addEventListener('change', event => {
    const root = event.target.closest('[data-ui-pillbox]');
    if (root?.hasAttribute('data-ui-pillbox') && event.target.tagName === 'SELECT') pills(root);
  });
  document.addEventListener('keydown', event => {
    const el = event.target;
    if (event.key === 'Escape') {
      for (const root of all(document, '[data-ui-dropdown][open]')) { root.open = false; $(root, 'summary').focus(); }
      for (const root of all(document, '[data-ui-context]')) if (!$(root, '.ui-context-panel').hidden) closeContext(root);
      for (const tip of all(document, '.ui-tooltip:hover, .ui-tooltip:focus')) tip.dataset.dismissed = '';
    }
    const context = el.closest('[data-ui-context]');
    if (context && (event.key === 'ContextMenu' || event.shiftKey && event.key === 'F10')) { event.preventDefault(); showContext(context, el); }
    if (el.matches('[role=tab]') && el.closest('[data-ui-tabs]')) {
      const root = el.closest('[data-ui-tabs]'), list = all(root, '[role=tab]:not(:disabled)');
      const vertical = el.closest('[role=tablist]')?.getAttribute('aria-orientation') === 'vertical';
      const keys = vertical ? ['ArrowUp', 'ArrowDown'] : ['ArrowLeft', 'ArrowRight'];
      if ([...keys, 'Home', 'End'].includes(event.key)) {
        event.preventDefault(); let i = list.indexOf(el);
        i = event.key === 'Home' ? 0 : event.key === 'End' ? list.length - 1 : (i + (event.key === keys[0] ? -1 : 1) + list.length) % list.length;
        tabs(root, list[i], true);
      }
    }
    const cmd = el.closest('[data-ui-command]');
    if (cmd) {
      const items = all(cmd, '[data-ui-command-item]').filter(item => !item.hidden && !item.disabled);
      if (event.key === 'ArrowDown' || event.key === 'ArrowUp') { event.preventDefault(); const i = items.indexOf(el); items[(i + (event.key === 'ArrowDown' ? 1 : -1) + items.length) % items.length]?.focus(); }
      if (event.key === 'Escape') { $(cmd, 'input').value = ''; command(cmd); $(cmd, 'input').focus(); }
      if (event.key === 'Enter' && el.hasAttribute('data-ui-command-search')) { event.preventDefault(); items[0]?.click(); }
    }
    if (el.hasAttribute('data-ui-pill-input') && event.key === 'Enter') { event.preventDefault(); addPill(el.closest('[data-ui-pillbox]')); }
    if (el.tagName === 'TEXTAREA' && (event.ctrlKey || event.metaKey)) {
      if (el.closest('[data-ui-composer]') && event.key === 'Enter' && !blocked(el)) { event.preventDefault(); el.form?.requestSubmit(); }
    }
  });
  for (const type of ['focusout','pointerout']) document.addEventListener(type, event => {
    const tip = event.target.closest?.('.ui-tooltip'); if (tip && !tip.contains(event.relatedTarget)) delete tip.dataset.dismissed;
  });
  document.addEventListener('live:navigated', () => init());
  document.addEventListener('live:navigating', () => { for (const dialog of all(document, 'dialog[data-ui-modal][open]')) dialog.close(); });
  function hook() { window.Live?.hook('morph.updated', ({ el }) => init(el)); }
  if (window.Live) hook(); else document.addEventListener('live:init', hook, { once: true });
  const observer = new MutationObserver(records => {
    for (const el of mounts.keys()) if (!el.isConnected) mounts.delete(el);
    for (const record of records) for (const node of record.addedNodes)
      if (node.nodeType === 1 && (node.matches(selectors) || node.querySelector(selectors))) init(node);
  });
  observer.observe(document.documentElement, { childList: true, subtree: true });
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', () => init(), { once: true }); else init();
})();
