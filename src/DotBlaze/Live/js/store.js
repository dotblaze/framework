export const components = new Map();
export const teleported = new WeakMap();
export const ownerOf = (el) => {
  for (let node = el; node; node = node.parentElement) {
    if (node.hasAttribute?.("live:id")) return node;
    if (teleported.has(node)) return teleported.get(node);
  }
};
