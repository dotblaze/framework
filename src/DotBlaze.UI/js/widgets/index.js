import { states, all, destroy } from "./shared.js";
import { editor } from "./editor.js";
import { picker } from "./picker.js";
import { chart } from "./chart.js";
import { board } from "./kanban.js";

(() => {
  if (window.DotBlazeWidgets) return;
  const selector = '[data-ui-rich-editor],[data-ui-picker],[data-ui-chart],[data-ui-kanban]';
  function init(scope = document) {
    for (const root of states.keys()) if (!root.isConnected) destroy(root);
    const roots = scope.matches?.(selector) ? [scope, ...all(scope, selector)] : all(scope, selector);
    for (const root of roots) {
      if (root.hasAttribute('data-ui-rich-editor')) editor(root);
      else if (root.hasAttribute('data-ui-picker')) picker(root);
      else if (root.hasAttribute('data-ui-chart')) chart(root);
      else board(root);
    }
  }
  window.DotBlazeWidgets = { init, get: root => states.get(typeof root === 'string' ? document.querySelector(root) : root), destroy };
  function hook() {
    window.Live?.hook('morph.updated', ({ el }) => init(el));
    window.Live?.hook('component.destroy', ({ component }) => { for (const root of states.keys()) if (root === component.el || component.el.contains(root)) destroy(root); });
  }
  if (window.Live) hook(); else document.addEventListener('live:init', hook, { once: true });
  document.addEventListener('live:navigating', () => { for (const root of [...states.keys()]) destroy(root); });
  document.addEventListener('live:navigated', () => init());
  document.addEventListener('reset', event => setTimeout(() => init(event.target), 0));
  // Widgets create DOM internally; only initialize newly introduced component roots, not every widget child.
  new MutationObserver(records => {
    for (const root of states.keys()) if (!root.isConnected) destroy(root);
    for (const record of records) for (const node of record.addedNodes)
      if (node.nodeType === 1 && (node.matches(selector) || node.querySelector(selector))) init(node);
    if (records.some(r => r.type === 'attributes' && r.attributeName === 'class'))
      for (const root of states.keys()) if (root.hasAttribute('data-ui-chart')) chart(root);
  }).observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: ['class'] });
  document.addEventListener('click', event => {
    const label = event.target.closest('label[for]'); if (!label) return;
    const source = document.getElementById(label.htmlFor), root = source?.closest('[data-ui-rich-editor]');
    if (root && states.has(root)) { event.preventDefault(); states.get(root).quill.focus(); }
  });
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', () => init(), { once: true }); else init();
})();
