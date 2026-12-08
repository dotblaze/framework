import { islandContext } from "./directives/live-island.js";
import { parseCall } from "./evaluator.js";
import { dispatch } from "./events.js";

export function run(component, expression, event, form, el = form ?? event?.target) {
  const extra = { form, ...islandContext(component, el) };
  const call = parseCall(expression, event);
  switch (call.method) {
    case "$set": component.set(call.params[0], call.params[1]); return component.commit([], extra);
    case "$toggle": component.set(call.params[0], !component.get(call.params[0])); return component.commit([], extra);
    case "$dispatch": return dispatch(call.params[0], call.params[1]);
    default: return component.commit([call], extra);
  }
}
