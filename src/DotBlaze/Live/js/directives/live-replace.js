export function replaceElement(component, from, to, init) {
  const replacement = to.cloneNode(true);
  if (from === component.el) {
    for (const child of [...from.children]) component.discardTree(child);
    for (const cleanup of component.mounts.get(from)?.cleanups ?? []) cleanup();
    component.mounts.delete(from);
    window.Alpine?.destroyTree(from);
    component.el = replacement;
  } else component.discardTree(from);
  from.replaceWith(replacement);
  init(replacement);
  window.Alpine?.initTree(replacement);
}

export function replaceChildren(component, from, to, init) {
  for (const child of [...from.children]) component.discardTree(child);
  from.replaceChildren(...[...to.childNodes].map(node => node.cloneNode(true)));
  init(from);
  window.Alpine?.initTree(from);
}
