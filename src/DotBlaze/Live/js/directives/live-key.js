import { ownerOf } from "../store.js";

export function getNodeKey(node) {
  const id = node.getAttribute?.("live:id");
  if (id) return "component:" + id;
  const key = node.getAttribute?.("live:key");
  return key ? ownerOf(node)?.getAttribute("live:id") + ":key:" + key : node.id && "id:" + node.id;
}
