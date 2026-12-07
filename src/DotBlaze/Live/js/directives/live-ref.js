export function refs(component) {
  return Object.fromEntries(component.ownElements().filter(el => el.hasAttribute("live:ref")).map(el => [el.getAttribute("live:ref"), el]));
}
