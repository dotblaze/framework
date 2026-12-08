import { islandContext } from "./live-island.js";
import { directives, duration } from "./shared.js";
import { parseCall } from "../evaluator.js";

export function restartPolls(component) {
  component.polls.forEach(clearInterval);
  component.polls = [];
  for (const el of component.ownElements()) for (const d of directives(el, "live:poll")) {
    const calls = d.value ? [parseCall(d.value)] : [{ method: "$refresh" }];
    component.polls.push(setInterval(() => { if (!document.hidden || d.mods.includes("keep-alive")) component.commit(calls, islandContext(component, el)); }, duration(d.mods, 2000)));
  }
}
