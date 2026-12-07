import Alpine from "alpinejs";

export function evaluate(component, expression) {
  const scope = new Proxy(CSP_BUILD ? { ...component.data, $live: null, $refs: null } : {}, {
    has: (_, name) => name === "$refs" || name === "$live" || Object.hasOwn(component.data, name),
    get: (_, name) => name === Symbol.unscopables ? undefined : name === "$live" ? scope : name === "$refs" ? component.refs : component.get(name),
  });
  try {
    if (CSP_BUILD) return Alpine.evaluateRaw(component.el, expression, { scope });
    return new Function("$live", `with ($live) { return (${expression}); }`)(scope);
  } catch (e) { console.error("[live expression]", expression, e); }
}

export function parseCall(expression, event) {
  const m = expression.trim().match(/^([\w$]+)\s*(?:\(([\s\S]*)\))?$/);
  if (!m) throw new Error(`[live] Cannot parse action "${expression}"`);
  const method = m[1], args = m[2]?.trim();
  if (!args) return { method, params: [] };
  const params = CSP_BUILD
    ? Alpine.evaluateRaw(document.documentElement, `[${args}]`, { scope: { $event: event } })
    : new Function("$event", `return [${args}];`)(event);
  return { method, params };
}
