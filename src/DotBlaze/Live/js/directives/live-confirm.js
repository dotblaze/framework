export function confirmed(el) {
  return !el.hasAttribute("live:confirm") || confirm(el.getAttribute("live:confirm"));
}
