/*! DotBlaze live components | MIT License */
(() => {
  "use strict";
  const components = new Map();
  const token = () => document.querySelector('meta[name="live-token"]')?.content ?? "";
  const ownerOf = (el) => el.closest("[live\\:id]");
  const equal = (a, b) => JSON.stringify(a) === JSON.stringify(b);
  const hooks = new Map();
  const trigger = (name, detail) => {
    for (const callback of hooks.get(name) ?? []) {
      try { callback(detail); } catch (e) { console.error("[live hook]", e); }
    }
  };
  const pathOf = name => {
    const parts = name.split(".");
    if (parts.some(p => !p || ["__proto__", "prototype", "constructor"].includes(p))) throw new Error("[live] Invalid property path");
    return parts;
  };
  const keyOf = (value, key) => value != null && !Object.hasOwn(value, key) ? Object.keys(value).find(k => k.toLowerCase() === key.toLowerCase()) ?? key : key;
  const readPath = (data, parts) => parts.reduce((value, part) => value?.[keyOf(value, part)], data);
  const writePath = (data, parts, value) => {
    const parent = readPath(data, parts.slice(0, -1));
    if (parent == null) throw new Error("[live] Cannot bind through a null value");
    parent[keyOf(parent, parts.at(-1))] = value;
  };
  const headers = () => ({ "Content-Type": "application/json", "Accept": "application/json", "RequestVerificationToken": token(), ...(window.DotBlazeSocketId ? { "X-Socket-ID": window.DotBlazeSocketId } : {}) });

  let requests = [], flushTimer;
  function request(payload) {
    return new Promise((resolve, reject) => {
      requests.push({ payload, resolve, reject });
      flushTimer ??= setTimeout(flush, 0);
    });
  }
  async function flush() {
    const queued = requests;
    requests = [];
    flushTimer = undefined;
    for (let at = 0; at < queued.length; at += 50) {
      const batch = queued.slice(at, at + 50);
      try {
        const response = await fetch(batch.length === 1 ? "/_live/update" : "/_live/batch", {
          method: "POST", headers: headers(),
          body: JSON.stringify(batch.length === 1 ? batch[0].payload : { components: batch.map(r => r.payload) }),
        });
        if (batch.length === 1) batch[0].resolve(response);
        else if (!response.ok) for (const r of batch) r.resolve(response.clone());
        else {
          const json = await response.json();
          if (json.components?.length !== batch.length) throw new Error("[live] Invalid batch response");
          json.components.forEach((result, i) => batch[i].resolve(new Response(result.body, { status: result.status })));
        }
      } catch (e) { for (const r of batch) r.reject(e); }
    }
  }

  // "live:model.live.debounce.500ms" -> { name: "live:model", mods: ["live", "debounce", "500ms"] }
  const directives = (el, prefix) => el.getAttributeNames()
    .filter(n => n === prefix || n.startsWith(prefix + "."))
    .map(n => ({ attr: n, name: prefix, mods: n.slice(prefix.length + 1).split(".").filter(Boolean), value: el.getAttribute(n) }));

  const duration = (mods, fallback) => {
    const m = mods.find(x => /^\d+(ms|s)$/.test(x));
    return m ? (m.endsWith("ms") ? parseInt(m) : parseInt(m) * 1000) : fallback;
  };

  const elementsOf = (component, selector) =>
    [component.el, ...component.el.querySelectorAll(selector)].filter(el => el.matches(selector) && ownerOf(el) === component.el);

  class Component {
    constructor(el) {
      this.el = el;
      this.id = el.getAttribute("live:id");
      this.pending = {};
      this.sent = {};
      this.uploads = new Map();
      this.chain = Promise.resolve();
      this.polls = [];
      this.debounces = {};
      this.accept(el.getAttribute("live:snapshot"), el.getAttribute("live:checksum"));
      el.removeAttribute("live:snapshot");
      el.removeAttribute("live:checksum");
      components.set(this.id, this);
      this.refresh();
      trigger("component.init", { component: this });
      if (el.hasAttribute("live:lazy")) {
        this.observer = new IntersectionObserver(entries => {
          if (!entries.some(e => e.isIntersecting)) return;
          this.observer.disconnect();
          el.removeAttribute("live:lazy");
          this.commit([{ method: "__lazyLoad" }]);
        });
        this.observer.observe(el);
      }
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
        const response = await request({ snapshot: this.snapshot, checksum: this.checksum, updates, calls, parent: extra.parent });
        if (this.destroyed) return;
        if (!response.ok) {
          this.pending = { ...updates, ...this.pending };
          if (response.status === 419) { if (confirm("This page has expired. Refresh the page?")) location.reload(); return; }
          const body = await response.text();
          window.dispatchEvent(new CustomEvent("live:error", { detail: { status: response.status, body, component: this } }));
          console.error(`[live] ${response.status}`, body);
          return;
        }
        const json = await response.json();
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
        for (const d of effects.dispatches ?? []) Live.dispatch(d.name, d.data, d.to);
        if (effects.redirect) window.location.href = effects.redirect;
      } catch (e) {
        this.pending = { ...updates, ...this.pending };
        window.dispatchEvent(new CustomEvent("live:error", { detail: { status: 0, component: this, error: e } }));
        throw e;
      } finally { this.sent = {}; loading(); this.notify(); this.refreshStates(); }
    }

    morph(html) {
      const root = this.el;
      trigger("morph.updating", { component: this, el: root });
      morphdom(root, html, {
        getNodeKey(node) {
          const id = node.getAttribute?.("live:id");
          if (id) return "component:" + id;
          const key = node.getAttribute?.("live:key");
          return key ? ownerOf(node)?.getAttribute("live:id") + ":key:" + key : node.id && "id:" + node.id;
        },
        onBeforeElUpdated(from, to) {
          if (from !== root && from.hasAttribute("live:id")) {
            components.get(from.getAttribute("live:id"))?.parentProps(to.getAttribute("live:props"));
            return false;
          }
          if (from.hasAttribute("live:ignore")) return false;
          if (from.hasAttribute("live:ignore.self")) {
            // morphdom has no attributes-only skip; keep the incoming attributes identical.
            for (const attr of [...to.attributes]) to.removeAttributeNode(attr);
            for (const attr of from.attributes) to.setAttributeNode(attr.cloneNode());
          }
          if (window.Alpine) Alpine.cloneNode(from, to);
          if (from.isEqualNode(to)) return false;
          if (from === document.activeElement && "value" in from && from.type !== "file") to.value = from.value;
          return true;
        },
        onNodeAdded(node) { if (node.nodeType === 1) init(node); return node; },
        onNodeDiscarded(node) {
          if (node.nodeType !== 1) return;
          components.get(node.getAttribute("live:id"))?.destroy();
          // morphdom visits discarded descendants separately, excluding keyed nodes it keeps.
          window.Alpine?.destroyTree(node, (el, callback) => callback(el));
        },
      });
      this.refresh();
      trigger("morph.updated", { component: this, el: root });
    }

    // After every render: input values from the state, loading elements hidden, polls restarted.
    refresh() {
      for (const el of elementsOf(this, "[live\\:cloak]")) el.removeAttribute("live:cloak");
      for (const el of this.ownElements()) {
        const model = directives(el, "live:model")[0];
        if (model && el !== document.activeElement) writeValue(el, this.get(model.value));
        for (const d of directives(el, "live:loading")) {
          if (d.mods.length === 0 || ["flex", "inline", "inline-block", "block", "grid", "table"].includes(d.mods[0])) el.style.display = "none";
        }
      }
      this.polls.forEach(clearInterval);
      this.polls = [];
      for (const el of this.ownElements()) for (const d of directives(el, "live:poll")) {
        const calls = d.value ? [parseCall(d.value)] : [{ method: "$refresh" }];
        this.polls.push(setInterval(() => { if (!document.hidden || d.mods.includes("keep-alive")) this.commit(calls); }, duration(d.mods, 2000)));
      }
      this.refreshStates();
    }

    ownElements() { return [this.el, ...this.el.querySelectorAll("*")].filter(el => ownerOf(el) === this.el); }

    refreshStates() {
      if (!this.data || this.destroyed) return;
      for (const el of this.ownElements()) {
        const targets = el.getAttribute("live:target")?.split(",").map(s => s.trim());
        const dirty = targets ? targets.some(name => this.dirty(name)) : this.dirty();
        for (const d of directives(el, "live:dirty")) toggleState(el, d, dirty);
        for (const d of directives(el, "live:offline")) toggleState(el, d, !navigator.onLine);
      }
    }

    syncUrl() {
      const url = new URL(location.href);
      let push = false;
      for (const [property, config] of Object.entries(this.memo.url ?? {})) {
        const value = this.data[property];
        const next = equal(value, config.defaultValue) || value == null ? null : String(value);
        if (url.searchParams.get(config.name) === next) continue;
        if (next === null) url.searchParams.delete(config.name); else url.searchParams.set(config.name, next);
        push ||= config.history;
      }
      if (url.href !== location.href) history[push ? "pushState" : "replaceState"](history.state, "", url);
    }

    restoreUrl() {
      const query = new URL(location.href).searchParams;
      for (const [property, config] of Object.entries(this.memo.url ?? {})) {
        const raw = query.get(config.name);
        const value = raw === null ? config.defaultValue : config.type === "boolean" ? raw.toLowerCase() === "true" :
          config.type === "number" ? Number(raw) : raw;
        this.set(property, value);
      }
      if (Object.keys(this.memo.url ?? {}).length) return this.commit([], { fromHistory: true });
    }

    // live:loading (show), .remove (hide), .class="..." (add classes), .class.remove, .attr="disabled"; live:target="Save,title" limits it.
    loading(on, targets, form) {
      const undo = [];
      for (const el of this.ownElements()) {
        const scope = el.getAttribute("live:target");
        if (scope && !scope.split(",").map(s => s.trim()).some(t => targets.includes(t.replace(/\(.*$/, "")))) continue;
        for (const d of directives(el, "live:loading")) {
          if (d.mods[0] === "class") {
            const classes = (d.value ?? "").split(" ").filter(Boolean);
            const remove = d.mods[1] === "remove";
            el.classList[remove ? "remove" : "add"](...classes);
            undo.push(() => el.classList[remove ? "add" : "remove"](...classes));
          } else if (d.mods[0] === "attr") {
            const name = d.value || "disabled";
            el.setAttribute(name, name);
            undo.push(() => el.removeAttribute(name));
          } else if (d.mods[0] === "remove") {
            const old = el.style.display;
            el.style.display = "none";
            undo.push(() => { el.style.display = old; });
          } else {
            el.style.display = ["flex", "inline", "inline-block", "block", "grid", "table"].includes(d.mods[0]) ? d.mods[0] : "";
            undo.push(() => { el.style.display = "none"; });
          }
        }
      }
      // Like Livewire: a submitting form's buttons are disabled until the response.
      if (form) for (const b of form.querySelectorAll("button, [type=submit]")) if (!b.disabled) { b.disabled = true; undo.push(() => { b.disabled = false; }); }
      return () => undo.forEach(f => f());
    }

    destroy() {
      if (this.destroyed) return;
      this.destroyed = true;
      this.polls.forEach(clearInterval);
      Object.values(this.debounces).forEach(clearTimeout);
      this.observer?.disconnect();
      for (const xhr of this.uploads.values()) xhr.abort();
      trigger("component.destroy", { component: this });
      components.delete(this.id);
    }
  }

  const stateStyles = new WeakMap();
  function toggleState(el, d, on) {
    let states = stateStyles.get(el);
    if (!states) stateStyles.set(el, states = new Map());
    if (!states.has(d.attr)) states.set(d.attr, {
      display: el.style.display, classes: (d.value ?? "").split(/\s+/).filter(Boolean).filter(c => el.classList.contains(c)),
      attribute: el.getAttribute(d.value || "disabled"),
    });
    const initial = states.get(d.attr);
    if (d.mods[0] === "class") for (const c of (d.value ?? "").split(/\s+/).filter(Boolean))
      el.classList.toggle(c, on ? !d.mods.includes("remove") : initial.classes.includes(c));
    else if (d.mods[0] === "attr") {
      const name = d.value || "disabled";
      if (on) el.setAttribute(name, name);
      else if (initial.attribute === null) el.removeAttribute(name); else el.setAttribute(name, initial.attribute);
    } else el.style.display = (d.mods.includes("remove") ? !on : on) ? initial.display : "none";
  }

  function readValue(el, current) {
    if (el.type === "checkbox") {
      if (!Array.isArray(current)) return el.checked;
      const values = current.filter(value => String(value) !== el.value);
      return el.checked ? [...values, el.value] : values;
    }
    if (el.type === "radio") return el.checked ? el.value : undefined;
    if (el.tagName === "SELECT" && el.multiple) return [...el.selectedOptions].map(o => o.value);
    return el.value;
  }

  function writeValue(el, value) {
    if (value === undefined || el.type === "file") return;
    if (el.type === "checkbox") el.checked = Array.isArray(value) ? value.some(v => String(v) === el.value) : !!value;
    else if (el.type === "radio") el.checked = String(value) === el.value;
    else if (el.tagName === "SELECT" && el.multiple) for (const o of el.options) o.selected = (value ?? []).map(String).includes(o.value);
    else el.value = value ?? "";
  }

  // "Save", "Delete(3)", "Add(1, 'x', $event.target.value)", "$set('name', 'x')"
  function parseCall(expression, event) {
    const m = expression.trim().match(/^([\w$]+)\s*(?:\(([\s\S]*)\))?$/);
    if (!m) throw new Error(`[live] Cannot parse action "${expression}"`);
    const params = m[2] && m[2].trim() ? new Function("$event", `return [${m[2]}];`)(event) : [];
    return { method: m[1], params };
  }

  function run(component, expression, event, form) {
    const call = parseCall(expression, event);
    switch (call.method) {
      case "$set": component.set(call.params[0], call.params[1]); return component.commit();
      case "$toggle": component.set(call.params[0], !component.get(call.params[0])); return component.commit();
      case "$dispatch": return Live.dispatch(call.params[0], call.params[1]);
      default: return component.commit([call], { form });
    }
  }

  const keys = { enter: "Enter", escape: "Escape", esc: "Escape", tab: "Tab", space: " ", up: "ArrowUp", down: "ArrowDown", left: "ArrowLeft", right: "ArrowRight" };

  function onEvent(type, event) {
    for (let el = event.target; el && el.nodeType === 1; el = el.parentElement) {
      const owner = ownerOf(el);
      const component = owner && components.get(owner.getAttribute("live:id"));
      if (!component) continue;
      for (const d of directives(el, "live:" + type)) {
        if (type === "keydown" && d.mods.length && !d.mods.some(k => (keys[k] ?? k) === event.key)) continue;
        if (d.mods.includes("prevent") || type === "submit") event.preventDefault();
        if (d.mods.includes("stop")) event.stopPropagation();
        if (d.mods.includes("self") && event.target !== el) continue;
        if (el.hasAttribute("live:confirm") && !confirm(el.getAttribute("live:confirm"))) { event.preventDefault(); return; }
        run(component, d.value, event, type === "submit" ? el : null);
      }
    }
  }

  async function onModel(type, event) {
    const el = event.target;
    if (!(el instanceof Element)) return;
    const model = directives(el, "live:model")[0];
    const owner = ownerOf(el);
    const component = owner && components.get(owner.getAttribute("live:id"));
    if (!model || !component) return;
    const name = model.value;

    if (el.type === "file") {
      if (type !== "change") return;
      return upload(component, name, el);
    }
    const value = readValue(el, component.get(name));
    if (value === undefined) return;

    const live = model.mods.includes("live"), blur = model.mods.includes("blur"), change = model.mods.includes("change") || model.mods.includes("lazy");
    if (type === "input" || type === "change") component.set(name, value);
    if (live && type === "input") {
      clearTimeout(component.debounces[name]);
      component.debounces[name] = setTimeout(() => component.commit(), duration(model.mods, 150));
    } else if ((blur && type === "focusout") || (change && type === "change") || (live && type === "change" && el.tagName === "SELECT")) {
      component.set(name, value);   // leaving a field sends its value even if unchanged, so its Updated hook (validation) runs
      component.commit();
    }
  }

  async function upload(component, name, el) {
    component.cancelUpload(name);
    const body = new FormData();
    for (const file of el.files) body.append("files", file);
    // The component's signed snapshot: the server checks it and the page's middleware before storing anything.
    body.append("snapshot", component.snapshot);
    body.append("checksum", component.checksum);
    const done = component.loading(true, [name]);
    const event = (type, detail = {}) => el.dispatchEvent(new CustomEvent("live:upload-" + type, { bubbles: true, detail: { name, component, ...detail } }));
    const xhr = new XMLHttpRequest();
    component.uploads.set(name, xhr);
    try {
      const completed = await new Promise((resolve, reject) => {
        xhr.open("POST", "/_live/upload");
        xhr.setRequestHeader("RequestVerificationToken", token());
        xhr.setRequestHeader("Accept", "application/json");
        xhr.upload.onprogress = e => { if (e.lengthComputable) event("progress", { progress: Math.round(e.loaded / e.total * 100) }); };
        xhr.onload = () => resolve(true);
        xhr.onabort = () => resolve(false);
        xhr.onerror = () => reject(new Error("Upload failed. Check your connection."));
        event("start");
        xhr.send(body);
      });
      if (!completed) { event("cancel"); return; }
      const json = JSON.parse(xhr.responseText);
      if (xhr.status < 200 || xhr.status >= 300) {
        event("error", { message: json.message ?? "Upload failed.", status: xhr.status });
        return;
      }
      if (json.effects?.redirect) { window.location.href = json.effects.redirect; return; }   // the page's middleware said no
      if (component.destroyed || component.uploads.get(name) !== xhr) return;
      component.set(name, el.multiple ? json.tokens : json.tokens[0]);
      event("progress", { progress: 100 });
      event("finish");
    } catch (e) { event("error", { message: e.message }); return; }
    finally {
      if (component.uploads.get(name) === xhr) component.uploads.delete(name);
      done();
    }
    await component.commit();
  }

  function init(root) {
    for (const el of [root, ...root.querySelectorAll("[live\\:id]")])
      if (el.hasAttribute?.("live:snapshot") && !components.has(el.getAttribute("live:id"))) new Component(el);
  }

  const Live = window.Live = {
    /** Dispatch an event to listening components ([On("name")]) and as a window event. */
    dispatch(name, data = null, to = null) {
      window.dispatchEvent(new CustomEvent(name, { detail: data }));
      for (const c of components.values()) {
        if (!(c.memo.listeners ?? []).includes(name)) continue;
        if (to && to !== c.memo.name && to !== "@" + c.id) continue;
        c.commit([{ method: "__dispatch", params: [name, data] }]);
      }
    },
    find: (id) => components.get(id),
    all: () => [...components.values()],
    init,
    hook(name, callback) {
      if (!hooks.has(name)) hooks.set(name, new Set());
      hooks.get(name).add(callback);
      return () => hooks.get(name)?.delete(callback);
    },
  };

  for (const type of ["online", "offline"]) window.addEventListener(type, () => { for (const c of components.values()) c.refreshStates(); });
  for (const type of ["click", "submit", "keydown", "dblclick"]) document.addEventListener(type, e => onEvent(type, e));
  for (const type of ["input", "change", "focusout"]) document.addEventListener(type, e => onModel(type, e));

  // Alpine bridge: $live.count, $live.count = 5 (sent with the next request), $live.Increment(), $live.$refresh().
  const magic = (Alpine) => Alpine.magic("live", (el, { cleanup }) => {
    const owner = ownerOf(el);
    const component = owner && components.get(owner.getAttribute("live:id"));
    if (!component) return undefined;
    component.reactive ??= Alpine.reactive({ version: 0 });
    return new Proxy({}, {
      get: (_, prop) => {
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
  if (window.Alpine) magic(window.Alpine); else document.addEventListener("alpine:init", () => magic(window.Alpine));

  document.dispatchEvent(new CustomEvent("live:init"));
  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", () => init(document.body));
  else init(document.body);
})();
