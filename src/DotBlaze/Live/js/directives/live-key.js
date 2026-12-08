import { ownerOf } from "../store.js";

export function getNodeKey(node, componentId) {
  const id = node.getAttribute?.("live:id");
  if (id) return "component:" + id;
  const island = node.getAttribute?.("live:island-id");
  if (island) return (ownerOf(node)?.getAttribute("live:id") ?? componentId) + ":island:" + island;
  const key = node.getAttribute?.("live:key");
  return key ? (ownerOf(node)?.getAttribute("live:id") ?? componentId) + ":key:" + key : node.id && "id:" + node.id;
}
