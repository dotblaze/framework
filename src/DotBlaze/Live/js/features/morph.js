import morphdom from "morphdom";
import { getNodeKey } from "../directives/live-key.js";
import { trigger } from "../hooks.js";
import { components } from "../store.js";
import { directives } from "../directives/shared.js";
import { cancelTransition, transition } from "../directives/live-transition.js";
import { replaceElement, replaceChildren } from "../directives/live-replace.js";
import { updateTeleport } from "../directives/live-teleport.js";
import { preserveIgnoredAttributes } from "../directives/live-ignore.js";

// Existing application scripts can also use the bundled DOM patcher through window.morphdom.
window.morphdom = morphdom;

export function morph(component, html, init, root = component.el) {
  trigger("morph.updating", { component, el: root });
  window.morphdom(root, html, {
    getNodeKey: node => getNodeKey(node, component.id),
    onBeforeElUpdated(from, to) {
      if (from._liveLeaving) { cancelTransition(from); delete from._liveLeaving; from.removeAttribute("data-live-leaving"); }
      if (from !== root && from.hasAttribute("live:id")) {
        components.get(from.getAttribute("live:id"))?.parentProps(to.getAttribute("live:props"));
        return false;
      }
      if (to.hasAttribute("live:island-preserve")) return false;
      if (from.hasAttribute("live:ignore")) return false;
      if (from.hasAttribute("live:replace.self")) {
        replaceElement(component, from, to, init);
        return false;
      }
      if (from.hasAttribute("live:replace") && !component.streamed.has(from)) {
        replaceChildren(component, from, to, init);
      }
      updateTeleport(component, from, to);
      preserveIgnoredAttributes(from, to);
      if (window.Alpine) Alpine.cloneNode(from, to);
      if (from.isEqualNode(to) && !from.querySelector('[live\\:replace], [live\\:replace\\.self]')) return false;
      if (from === document.activeElement && "value" in from && from.type !== "file") to.value = from.value;
      return true;
    },
    onBeforeElChildrenUpdated(from) { return !component.streamed.has(from); },
    onNodeAdded(node) {
      if (node.nodeType === 1) { init(node); transition(node, true); }
      return node;
    },
    onBeforeNodeDiscarded(node) {
      if (node.nodeType !== 1 || !directives(node, "live:transition").length) return true;
      if (node._liveLeaving) return false;
      node._liveLeaving = true;
      node.setAttribute("data-live-leaving", "");
      transition(node, false, () => { component.discardTree(node); node.remove(); });
      return false;
    },
    onNodeDiscarded(node) {
      // morphdom visits discarded descendants separately, excluding keyed nodes it keeps.
      if (node.nodeType === 1) component.discard(node);
    },
  });
  component.refresh();
  trigger("morph.updated", { component, el: root });
}
