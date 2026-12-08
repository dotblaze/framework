import { focusBack, closeContext, showContext } from "./context.js";
import { tabs } from "./tabs.js";
import { otp } from "./otp.js";
import { carousel } from "./carousel.js";
import { command } from "./command.js";
import { pills, addPill } from "./pillbox.js";
import { board, moveCard } from "./kanban.js";
import { $, all, blocked, openers, mounts } from "./shared.js";

(() => {
  if (window.DotBlazeUI) return;
  const selectors = '[data-ui-tabs],[data-ui-carousel],[data-ui-pillbox],[data-ui-kanban],[data-ui-command],input.ui-otp';
  function init(root = document) {
    for (const el of (root.matches?.(selectors) ? [root, ...all(root, selectors)] : all(root, selectors))) {
      if (!mounts.has(el)) mounts.set(el, {});
      if (el.matches('input.ui-otp')) otp(el);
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
