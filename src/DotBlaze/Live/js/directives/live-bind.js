function bindAttribute(el, name, value) {
  // Bind data, never install executable attributes or alter component ownership.
  if (!/^[a-zA-Z_:][\w:.-]*$/.test(name) || /^(on|live:|x-)/i.test(name) || ["srcdoc", "innerhtml", "outerhtml"].includes(name.toLowerCase())) return;
  if (["href", "src", "action", "formaction", "xlink:href"].includes(name.toLowerCase()) && /^(javascript|vbscript|data):/i.test(String(value).replace(/[\u0000- ]/g, ""))) value = null;
  if (value === false || value == null) el.removeAttribute(name);
  else el.setAttribute(name, value === true ? "" : String(value));
}

export function refreshBindings(component, el) {
  for (const attr of el.getAttributeNames().filter(name => name.startsWith("live:bind:")))
    bindAttribute(el, attr.slice(10), component.evaluate(el.getAttribute(attr)));
  const binding = el.getAttribute("live:bind");
  if (binding) for (const [name, value] of Object.entries(component.evaluate(binding) ?? {})) bindAttribute(el, name, value);
}
