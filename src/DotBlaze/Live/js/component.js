import { patchIslands } from "./directives/live-island.js";
import { refs } from "./directives/live-ref.js";
import { components, ownerOf } from "./store.js";
import { trigger } from "./hooks.js";
import { observeLazy } from "./directives/live-lazy.js";
import { pathOf, readPath, writePath, equal } from "./utils/properties.js";
import { request } from "./request/index.js";
import { directives } from "./directives/shared.js";
import { download } from "./features/download.js";
import { dispatch } from "./events.js";
import { readResponse } from "./request/stream.js";
import { applyStream } from "./directives/live-stream.js";
import { morph } from "./features/morph.js";
import { refreshDirectives, mountDirectives, refreshStates } from "./directives/index.js";
import { evaluate } from "./evaluator.js";
import { syncUrl, restoreUrl } from "./features/url.js";
import { loading } from "./directives/live-loading.js";
import { currentLinks } from "./directives/live-current.js";

export class Component {
  constructor(el) {
    this.el = el;
    this.id = el.getAttribute("live:id");
    this.pending = {};
    this.sent = {};
    this.uploads = new Map();
    this.chain = Promise.resolve();
    this.polls = [];
    this.debounces = {};
    this.mounts = new Map();
    this.teleports = new Map();
    this.streamed = new Set();
    this.accept(el.getAttribute("live:snapshot"), el.getAttribute("live:checksum"));
    el.removeAttribute("live:snapshot");
    el.removeAttribute("live:checksum");
    components.set(this.id, this);
    this.refresh();
    trigger("component.init", { component: this });
    observeLazy(this, el);
  }

  accept(snapshot, checksum) {
    this.snapshot = snapshot;
    this.checksum = checksum;
    const parsed = JSON.parse(snapshot);
    this.data = parsed.data;
    this.memo = parsed.memo;
    this.notify();
  }

  get(name) {
    if (this.reactive) void this.reactive.version;
    const parts = pathOf(name), root = parts[0];
    let value = this.data[root];
    for (const [key, update] of Object.entries({ ...this.sent, ...this.pending })) {
      if (key === root) value = update;
      else if (key.startsWith(root + ".")) {
        value = structuredClone(value);
        writePath(value, pathOf(key).slice(1), update);
      }
    }
    return readPath(value, parts.slice(1));
  }
  set(name, value) {
    pathOf(name);
    for (const key of Object.keys(this.pending)) if (key.startsWith(name + ".")) delete this.pending[key];
    // Alpine values may be proxies; component state is JSON on the wire.
    this.pending[name] = value === undefined ? undefined : JSON.parse(JSON.stringify(value));
    this.notify();
    this.refreshStates();
  }
  notify() { if (this.reactive) this.reactive.version++; }
  dirty(name) {
    return name ? !equal(this.get(name), readPath(this.data, pathOf(name))) :
      Object.keys({ ...this.sent, ...this.pending }).some(key => this.dirty(key));
  }
  cancelUpload(name) { this.uploads.get(name)?.abort(); }
  parentProps(raw) {
    if (!raw) return;
    const props = JSON.parse(raw);
    if (Object.entries(props.values).some(([name, value]) => !equal(this.get(name), value)))
      this.commit([], { parent: props.token });
  }

  // Queue a request: updates collected so far plus these calls. Requests per component run one at a time.
  commit(calls = [], extra = {}) {
    this.chain = this.chain.then(() => !this.destroyed && this.send(calls, extra)).catch(e => console.error("[live]", e));
    return this.chain;
  }

  async send(calls, extra) {
    const updates = this.pending;
    this.pending = {};
    this.sent = updates;
    const loading = this.loading(true, calls.map(c => c.method).concat(Object.keys(updates)), extra.form);
    try {
      this.streamed.clear();
      const response = await request({ snapshot: this.snapshot, checksum: this.checksum, updates, calls, parent: extra.parent, island: extra.island },
        this.ownElements().some(el => directives(el, "live:stream").length));
      if (this.destroyed) return;
      if (!response.ok) {
        this.pending = { ...updates, ...this.pending };
        if (response.status === 419) { if (confirm("This page has expired. Refresh the page?")) location.reload(); return; }
        const body = await response.text();
        // 404 with expired: the page's path no longer resolves to the route the component was rendered on.
        if (response.status === 404 && expired(body)) { if (confirm("This page has expired. Refresh the page?")) location.reload(); return; }
        window.dispatchEvent(new CustomEvent("live:error", { detail: { status: response.status, body, component: this } }));
        console.error(`[live] ${response.status}`, body);
        return;
      }
      const json = await this.readResponse(response);
      if (this.destroyed) return;
      this.sent = {};
      if (json.snapshot) this.accept(json.snapshot, json.checksum);   // absent when the page's middleware redirects
      if (json.html != null) this.morph(json.html);
      if (!extra.fromHistory) this.syncUrl();
      const binding = this.memo.model;
      if (binding && !extra.parent) {
        const parent = components.get(binding.Parent);
        const value = this.get(binding.ChildProperty);
        if (parent && !equal(parent.get(binding.Property), value)) { parent.set(binding.Property, value); parent.commit(); }
      }
      const effects = json.effects ?? {};
      patchIslands(this, effects.islands, init);
      for (const frame of effects.streams ?? []) this.stream(frame);
      if (effects.download) download(effects.download);
      for (const d of effects.dispatches ?? []) dispatch(d.name, d.data, d.to);
      if (effects.redirect) window.location.href = effects.redirect;
    } catch (e) {
      this.pending = { ...updates, ...this.pending };
      window.dispatchEvent(new CustomEvent("live:error", { detail: { status: e.status ?? 0, component: this, error: e } }));
      throw e;
    } finally { this.sent = {}; this.streamed.clear(); loading(); this.notify(); this.refreshStates(); }
  }

  readResponse(response) { return readResponse(this, response); }
  stream(frame) { return applyStream(this, frame, init); }

  discard(el) {
    for (const cleanup of this.mounts.get(el)?.cleanups ?? []) cleanup();
    this.mounts.delete(el);
    components.get(el.getAttribute("live:id"))?.destroy();
    window.Alpine?.destroyTree(el, (node, callback) => callback(node));
  }

  discardTree(el) {
    for (const node of [el, ...el.querySelectorAll("*")]) this.discard(node);
  }

  morph(html, root = this.el) { morph(this, html, init, root); }
  refresh() { refreshDirectives(this); }

  ownElements() {
    const roots = [this.el, ...[...this.teleports.values()].flat()];
    return [...new Set(roots.flatMap(el => el.nodeType === 1 ? [el, ...el.querySelectorAll("*")] : []))]
      .filter(el => ownerOf(el) === this.el && !el.closest('[data-live-leaving]'));
  }

  get refs() { return refs(this); }

  evaluate(expression) { return evaluate(this, expression); }

  mount(el) { mountDirectives(this, el, init); }
  refreshStates() { refreshStates(this); }
  syncUrl() { syncUrl(this); }
  restoreUrl() { return restoreUrl(this); }
  loading(on, targets, form) { return loading(this, on, targets, form); }

  destroy() {
    if (this.destroyed) return;
    this.destroyed = true;
    this.polls.forEach(clearInterval);
    Object.values(this.debounces).forEach(clearTimeout);
    this.observer?.disconnect();
    this.reader?.cancel().catch(() => {});
    for (const state of this.mounts.values()) for (const cleanup of state.cleanups) cleanup();
    this.mounts.clear();
    for (const xhr of this.uploads.values()) xhr.abort();
    trigger("component.destroy", { component: this });
    components.delete(this.id);
  }
}

export function init(root) {
  for (const el of [root, ...root.querySelectorAll("[live\\:id]")])
    if (el.hasAttribute?.("live:snapshot") && !components.has(el.getAttribute("live:id"))) new Component(el);
  currentLinks();
}

function expired(body) {
  try { return JSON.parse(body)?.expired === true; } catch { return false; }
}
