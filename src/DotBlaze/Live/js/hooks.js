const hooks = new Map();
export const trigger = (name, detail) => {
  for (const callback of hooks.get(name) ?? []) {
    try { callback(detail); } catch (e) { console.error("[live hook]", e); }
  }
};

export function hook(name, callback) {
  if (!hooks.has(name)) hooks.set(name, new Set());
  hooks.get(name).add(callback);
  return () => hooks.get(name)?.delete(callback);
}
