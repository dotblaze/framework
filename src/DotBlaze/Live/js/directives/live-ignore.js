export function preserveIgnoredAttributes(from, to) {
  if (from.hasAttribute("live:ignore.self")) {
    // morphdom has no attributes-only skip; keep the incoming attributes identical.
    for (const attr of [...to.attributes]) to.removeAttributeNode(attr);
    for (const attr of from.attributes) to.setAttributeNode(attr.cloneNode());
  }
}
