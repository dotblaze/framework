import { components, ownerOf } from "./store.js";

// Alpine bridge: $live.count, $live.count = 5 (sent with the next request), $live.Increment(), $live.$refresh().
export const magic = (Alpine) => Alpine.magic("live", (el, { cleanup }) => {
  const owner = ownerOf(el);
  const component = owner && components.get(owner.getAttribute("live:id"));
  if (!component) return undefined;
  component.reactive ??= Alpine.reactive({ version: 0 });
  return new Proxy({}, {
    get: (_, prop) => {
      if (prop === "$refs") { void component.reactive.version; return component.refs; }
      if (prop === "$refresh") return () => component.commit([{ method: "$refresh" }]);
      if (prop === "$commit") return () => component.commit();
      if (prop === "$cancelUpload") return name => component.cancelUpload(name);
      if (prop === "$entangle") return (name, live = false) => {
        const interceptor = Alpine.interceptor((initial, get, set) => {
          const release = Alpine.entangle(
            { get: () => component.get(name), set: value => { component.set(name, value); if (live) component.commit(); } },
            { get, set },
          );
          cleanup(release);
          return structuredClone(component.get(name));
        }, value => Object.defineProperty(value, "live", { get() { live = true; return value; } }));
        return interceptor(component.get(name));
      };
      if (typeof prop === "string" && prop in component.data) return component.get(prop);
      return (...params) => component.commit([{ method: prop, params }]);
    },
    set: (_, prop, value) => { component.set(prop, value); return true; },
  });
});
