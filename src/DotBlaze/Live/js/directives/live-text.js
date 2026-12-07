export function refreshText(component, el) {
  if (el.hasAttribute("live:text")) el.textContent = component.evaluate(el.getAttribute("live:text")) ?? "";
}
