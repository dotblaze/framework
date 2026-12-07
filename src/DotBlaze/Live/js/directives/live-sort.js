import { ownerOf } from "../store.js";
import { parseCall } from "../evaluator.js";

export function sortable(component, list) {
  let dragged, handle;
  const items = () => [...list.children].filter(el => el.hasAttribute("live:sort:item") && ownerOf(el) === component.el);
  const itemOf = target => items().find(el => el === target || el.contains(target));
  const prepare = () => {
    for (const item of items()) {
      item.draggable = true;
      const focus = item.querySelector('[live\\:sort\\:handle]') || item;
      if (!focus.hasAttribute("tabindex")) focus.tabIndex = 0;
      if (!focus.hasAttribute("aria-label")) focus.setAttribute("aria-label", "Reorder item with Arrow Up and Arrow Down");
    }
  };
  const move = (item, position) => {
    const all = items(), before = all.indexOf(item);
    if (before < 0 || position === before || position < 0 || position >= all.length) return;
    list.insertBefore(item, position > before ? all[position].nextSibling : all[position]);
    const call = parseCall(list.getAttribute("live:sort"));
    component.commit([{ method: call.method, params: [item.getAttribute("live:sort:item"), position] }]);
  };
  const handlers = {
    pointerdown: event => { handle = event.target.closest('[live\\:sort\\:handle]'); },
    dragstart: event => {
      const item = itemOf(event.target);
      if (!item || item.querySelector('[live\\:sort\\:handle]') && !item.contains(handle)) { event.preventDefault(); return; }
      dragged = item;
      event.dataTransfer.effectAllowed = "move";
      event.dataTransfer.setData("text/plain", item.getAttribute("live:sort:item"));
    },
    dragover: event => { if (dragged && itemOf(event.target)) { event.preventDefault(); event.dataTransfer.dropEffect = "move"; } },
    drop: event => { const target = itemOf(event.target); if (dragged && target) { event.preventDefault(); move(dragged, items().indexOf(target)); } dragged = handle = null; },
    dragend: () => { dragged = handle = null; },
    keydown: event => {
      const item = itemOf(event.target);
      if (!item || !["ArrowUp", "ArrowDown"].includes(event.key) || event.target !== (item.querySelector('[live\\:sort\\:handle]') || item)) return;
      event.preventDefault();
      move(item, items().indexOf(item) + (event.key === "ArrowUp" ? -1 : 1));
      event.target.focus();
    },
  };
  prepare();
  const observer = new MutationObserver(prepare);
  observer.observe(list, { childList: true, subtree: true });
  for (const [name, handler] of Object.entries(handlers)) list.addEventListener(name, handler);
  return () => { observer.disconnect(); for (const [name, handler] of Object.entries(handlers)) list.removeEventListener(name, handler); };
}
