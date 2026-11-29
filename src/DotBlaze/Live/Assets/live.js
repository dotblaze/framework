/*! DotBlaze live components | MIT License */
(() => {
  "use strict";
  const components = new Map();
  const token = () => document.querySelector('meta[name="live-token"]')?.content ?? "";
  const teleported = new WeakMap();
  const ownerOf = (el) => {
    for (let node = el; node; node = node.parentElement) {
      if (node.hasAttribute?.("live:id")) return node;
      if (teleported.has(node)) return teleported.get(node);
    }
  };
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
  function request(payload, solo = false) {
    return new Promise((resolve, reject) => {
      requests.push({ payload, solo, resolve, reject });
      flushTimer ??= setTimeout(flush, 0);
    });
  }
  async function flush() {
    const queued = requests;
    requests = [];
    flushTimer = undefined;
    const groups = queued.filter(r => r.solo).map(r => [r]);
    const bundled = queued.filter(r => !r.solo);
    for (let at = 0; at < bundled.length; at += 50) groups.push(bundled.slice(at, at + 50));
    await Promise.all(groups.map(async batch => {
      try {
        const response = await fetch(batch.length === 1 ? "/_live/update" : "/_live/batch", {
          method: "POST", headers: { ...headers(), Accept: batch.length === 1 ? "application/x-ndjson" : "application/json" },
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
    }));
  }

  // "live:model.live.debounce.500ms" -> { name: "live:model", mods: ["live", "debounce", "500ms"] }
  const directives = (el, prefix) => el.getAttributeNames()
    .filter(n => n === prefix || n.startsWith(prefix + "."))
    .map(n => ({ attr: n, name: prefix, mods: n.slice(prefix.length + 1).split(".").filter(Boolean), value: el.getAttribute(n) }));

  const duration = (mods, fallback) => {
    const m = mods.find(x => /^\d+(ms|s)$/.test(x));
    return m ? (m.endsWith("ms") ? parseInt(m) : parseInt(m) * 1000) : fallback;
  };

  const elementsOf = (component, selector) => component.ownElements().filter(el => el.matches(selector));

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
      this.mounts = new Map();
      this.teleports = new Map();
      this.streamed = new Set();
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
        this.streamed.clear();
        const response = await request({ snapshot: this.snapshot, checksum: this.checksum, updates, calls, parent: extra.parent },
          this.ownElements().some(el => directives(el, "live:stream").length));
        if (this.destroyed) return;
        if (!response.ok) {
          this.pending = { ...updates, ...this.pending };
          if (response.status === 419) { if (confirm("This page has expired. Refresh the page?")) location.reload(); return; }
          const body = await response.text();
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
        for (const frame of effects.streams ?? []) this.stream(frame);
        if (effects.download) download(effects.download);
        for (const d of effects.dispatches ?? []) Live.dispatch(d.name, d.data, d.to);
        if (effects.redirect) window.location.href = effects.redirect;
      } catch (e) {
        this.pending = { ...updates, ...this.pending };
        window.dispatchEvent(new CustomEvent("live:error", { detail: { status: e.status ?? 0, component: this, error: e } }));
        throw e;
      } finally { this.sent = {}; this.streamed.clear(); loading(); this.notify(); this.refreshStates(); }
    }

    async readResponse(response) {
      if (!response.headers.get("Content-Type")?.includes("application/x-ndjson")) return response.json();
      const reader = this.reader = response.body.getReader(), decoder = new TextDecoder();
      let buffer = "", result;
      const line = raw => {
        if (!raw.trim()) return;
        const frame = JSON.parse(raw);
        if (frame.error) throw Object.assign(new Error(frame.error.message), { status: frame.error.status });
        if (frame.stream) this.stream(frame.stream);
        if (frame.result) result = frame.result;
      };
      try {
        while (!this.destroyed) {
          const { value, done } = await reader.read();
          buffer += decoder.decode(value, { stream: !done });
          let end;
          while ((end = buffer.indexOf("\n")) >= 0) { line(buffer.slice(0, end)); buffer = buffer.slice(end + 1); }
          if (done) { line(buffer); break; }
        }
        if (!result && !this.destroyed) throw new Error("[live] Stream ended without a result");
        return result;
      } finally { await reader.cancel().catch(() => {}); reader.releaseLock(); this.reader = null; }
    }

    stream(frame) {
      if (this.destroyed) return;
      for (const el of this.ownElements()) for (const d of directives(el, "live:stream")) {
        if (d.value !== frame.target) continue;
        this.streamed.add(el);
        const replace = frame.replace || d.mods.includes("replace");
        const mutate = () => {
          if (replace) { for (const child of [...el.children]) this.discardTree(child); el.replaceChildren(); }
          if (frame.html) el.insertAdjacentHTML("beforeend", frame.content ?? "");
          else el.append(document.createTextNode(frame.content ?? ""));
          init(el);
          window.Alpine?.initTree(el);
        };
        if (window.Alpine) Alpine.mutateDom(mutate); else mutate();
      }
      this.refresh();
    }

    discard(el) {
      for (const cleanup of this.mounts.get(el)?.cleanups ?? []) cleanup();
      this.mounts.delete(el);
      components.get(el.getAttribute("live:id"))?.destroy();
      window.Alpine?.destroyTree(el, (node, callback) => callback(node));
    }

    discardTree(el) {
      for (const node of [el, ...el.querySelectorAll("*")]) this.discard(node);
    }

    morph(html) {
      const component = this, root = this.el;
      trigger("morph.updating", { component: this, el: root });
      morphdom(root, html, {
        getNodeKey(node) {
          const id = node.getAttribute?.("live:id");
          if (id) return "component:" + id;
          const key = node.getAttribute?.("live:key");
          return key ? ownerOf(node)?.getAttribute("live:id") + ":key:" + key : node.id && "id:" + node.id;
        },
        onBeforeElUpdated(from, to) {
          if (from._liveLeaving) { cancelTransition(from); delete from._liveLeaving; from.removeAttribute("data-live-leaving"); }
          if (from !== root && from.hasAttribute("live:id")) {
            components.get(from.getAttribute("live:id"))?.parentProps(to.getAttribute("live:props"));
            return false;
          }
          if (from.hasAttribute("live:ignore")) return false;
          if (from.hasAttribute("live:replace.self")) {
            const replacement = to.cloneNode(true);
            if (from === root) {
              for (const child of [...from.children]) component.discardTree(child);
              for (const cleanup of component.mounts.get(from)?.cleanups ?? []) cleanup();
              component.mounts.delete(from);
              window.Alpine?.destroyTree(from);
              component.el = replacement;
            } else component.discardTree(from);
            from.replaceWith(replacement);
            init(replacement);
            window.Alpine?.initTree(replacement);
            return false;
          }
          if (from.hasAttribute("live:replace") && !component.streamed.has(from)) {
            for (const child of [...from.children]) component.discardTree(child);
            from.replaceChildren(...[...to.childNodes].map(node => node.cloneNode(true)));
            init(from);
            window.Alpine?.initTree(from);
          }
          if (from.tagName === "TEMPLATE" && from.hasAttribute("live:teleport") && (from.innerHTML !== to.innerHTML || from.getAttribute("live:teleport") !== to.getAttribute("live:teleport"))) {
            for (const cleanup of component.mounts.get(from)?.cleanups ?? []) cleanup();
            component.mounts.delete(from);
            from.innerHTML = to.innerHTML;
          }
          if (from.hasAttribute("live:ignore.self")) {
            // morphdom has no attributes-only skip; keep the incoming attributes identical.
            for (const attr of [...to.attributes]) to.removeAttributeNode(attr);
            for (const attr of from.attributes) to.setAttributeNode(attr.cloneNode());
          }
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
      this.refresh();
      trigger("morph.updated", { component: this, el: root });
    }

    // After every render: input values from the state, loading elements hidden, polls restarted.
    refresh() {
      if (this.destroyed) return;
      for (const el of this.mounts.keys()) if (!el.isConnected || ownerOf(el) !== this.el) this.discard(el);
      for (const el of this.ownElements()) this.mount(el);
      // Teleported nodes are owned here but live outside the component's DOM tree.
      for (const el of this.ownElements()) this.mount(el);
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

    ownElements() {
      const roots = [this.el, ...[...this.teleports.values()].flat()];
      return [...new Set(roots.flatMap(el => el.nodeType === 1 ? [el, ...el.querySelectorAll("*")] : []))]
        .filter(el => ownerOf(el) === this.el && !el.closest('[data-live-leaving]'));
    }

    get refs() {
      return Object.fromEntries(this.ownElements().filter(el => el.hasAttribute("live:ref")).map(el => [el.getAttribute("live:ref"), el]));
    }

    evaluate(expression) {
      const scope = new Proxy({}, {
        has: (_, name) => name === "$refs" || name === "$live" || Object.hasOwn(this.data, name),
        get: (_, name) => name === Symbol.unscopables ? undefined : name === "$live" ? scope : name === "$refs" ? this.refs : this.get(name),
      });
      try { return new Function("$live", `with ($live) { return (${expression}); }`)(scope); }
      catch (e) { console.error("[live expression]", expression, e); }
    }

    mount(el) {
      if (this.mounts.has(el)) return;
      const state = { cleanups: [] };
      this.mounts.set(el, state);
      state.cleanups.push(() => cancelTransition(el));
      if (el.tagName === "TEMPLATE" && el.hasAttribute("live:teleport")) {
        let target;
        try { target = document.querySelector(el.getAttribute("live:teleport")); } catch {}
        if (!target) { console.error("[live] Teleport target not found", el.getAttribute("live:teleport")); return; }
        const fragment = el.content.cloneNode(true), nodes = [...fragment.childNodes];
        for (const node of nodes) if (node.nodeType === 1) {
          teleported.set(node, this.el);
          node._x_teleportBack = el;
          // Source x-data must initialize before a target that precedes it in document order.
          node._x_ignore = true;
        }
        this.teleports.set(el, nodes);
        const insert = () => {
          target.append(fragment);
          for (const node of nodes) if (node.nodeType === 1) {
            init(node);
            queueMicrotask(() => {
              if (node.isConnected && window.Alpine) { delete node._x_ignore; Alpine.addScopeToNode(node, {}, el); Alpine.initTree(node); }
            });
          }
        };
        if (window.Alpine) Alpine.mutateDom(insert); else insert();
        state.cleanups.push(() => {
          this.teleports.delete(el);
          for (const node of nodes) {
            if (node.nodeType === 1) { this.discardTree(node); teleported.delete(node); }
            node.remove();
          }
        });
      }
      const initial = el.getAttribute("live:init");
      if (initial) queueMicrotask(() => { if (!this.destroyed && el.isConnected && this.mounts.get(el) === state) run(this, initial); });
      for (const d of directives(el, "live:intersect")) {
        const threshold = d.mods.includes("full") ? 1 : d.mods.includes("half") ? 0.5 : 0;
        let previous = false;
        const observer = new IntersectionObserver(entries => {
          for (const entry of entries) {
            const visible = entry.isIntersecting && entry.intersectionRatio >= threshold;
            if (visible === previous) continue;
            previous = visible;
            if (visible === !d.mods.includes("leave")) {
              run(this, d.value);
              if (d.mods.includes("once")) { observer.disconnect(); break; }
            }
          }
        }, { threshold });
        observer.observe(el);
        state.cleanups.push(() => observer.disconnect());
      }
      if (el.hasAttribute("live:sort")) state.cleanups.push(sortable(this, el));
    }

    refreshStates() {
      if (!this.data || this.destroyed) return;
      for (const el of this.ownElements()) {
        const targets = el.getAttribute("live:target")?.split(",").map(s => s.trim());
        const dirty = targets ? targets.some(name => this.dirty(name)) : this.dirty();
        for (const d of directives(el, "live:dirty")) toggleState(el, d, dirty);
        for (const d of directives(el, "live:offline")) toggleState(el, d, !navigator.onLine);
        if (el.hasAttribute("live:text")) el.textContent = this.evaluate(el.getAttribute("live:text")) ?? "";
        for (const attr of el.getAttributeNames().filter(name => name.startsWith("live:bind:")))
          bindAttribute(el, attr.slice(10), this.evaluate(el.getAttribute(attr)));
        const binding = el.getAttribute("live:bind");
        if (binding) for (const [name, value] of Object.entries(this.evaluate(binding) ?? {})) bindAttribute(el, name, value);
        if (el.hasAttribute("live:show")) {
          const visible = !!this.evaluate(el.getAttribute("live:show")), state = this.mounts.get(el);
          if (state && visible !== state.visible) {
            state.display ??= el.style.display === "none" ? "" : el.style.display;
            const mounted = state.visible !== undefined;
            state.visible = visible;
            if (visible) el.style.display = state.display;
            if (mounted) transition(el, visible, () => { if (!visible) el.style.display = "none"; });
            else if (!visible) el.style.display = "none";
          } else if (!visible && !transitions.has(el)) el.style.display = "none";
        }
      }
      currentLinks();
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
      this.reader?.cancel().catch(() => {});
      for (const state of this.mounts.values()) for (const cleanup of state.cleanups) cleanup();
      this.mounts.clear();
      for (const xhr of this.uploads.values()) xhr.abort();
      trigger("component.destroy", { component: this });
      components.delete(this.id);
    }
  }

  function download(file) {
    const bytes = Uint8Array.from(atob(file.content), char => char.charCodeAt(0));
    const url = URL.createObjectURL(new Blob([bytes], { type: file.contentType || "application/octet-stream" }));
    const link = document.createElement("a");
    link.href = url;
    link.download = file.name || "download";
    document.body.append(link);
    try { link.click(); } finally { link.remove(); setTimeout(() => URL.revokeObjectURL(url), 0); }
  }

  function bindAttribute(el, name, value) {
    // Bind data, never install executable attributes or alter component ownership.
    if (!/^[a-zA-Z_:][\w:.-]*$/.test(name) || /^(on|live:|x-)/i.test(name) || ["srcdoc", "innerhtml", "outerhtml"].includes(name.toLowerCase())) return;
    if (["href", "src", "action", "formaction", "xlink:href"].includes(name.toLowerCase()) && /^(javascript|vbscript|data):/i.test(String(value).replace(/[\u0000- ]/g, ""))) value = null;
    if (value === false || value == null) el.removeAttribute(name);
    else el.setAttribute(name, value === true ? "" : String(value));
  }

  function currentLinks() {
    for (const el of document.querySelectorAll("a")) for (const d of directives(el, "live:current")) {
      const url = new URL(el.href, location.href), path = url.pathname.replace(/\/$/, "") || "/";
      const here = location.pathname.replace(/\/$/, "") || "/";
      const active = url.origin === location.origin && (here === path || !d.mods.includes("exact") && path !== "/" && here.startsWith(path + "/"));
      for (const name of (d.value || "active").split(/\s+/).filter(Boolean)) el.classList.toggle(name, active);
    }
  }

  const transitions = new WeakMap();
  function cancelTransition(el) {
    const state = transitions.get(el);
    if (state) { clearTimeout(state.timer); state.animation.cancel(); transitions.delete(el); }
  }
  function transition(el, enter, done = () => {}) {
    cancelTransition(el);
    const d = directives(el, "live:transition")[0];
    if (!d || !el.animate || matchMedia("(prefers-reduced-motion: reduce)").matches || d.mods.includes(enter ? "out" : "in")) { done(); return; }
    const hidden = d.mods.includes("opacity") ? { opacity: 0 } : { opacity: 0, transform: "scale(.95)" };
    const shown = d.mods.includes("opacity") ? { opacity: 1 } : { opacity: 1, transform: "scale(1)" };
    const ms = duration(d.mods, 150), animation = el.animate(enter ? [hidden, shown] : [shown, hidden], { duration: ms, easing: "ease", fill: "both" });
    const state = { animation };
    const finish = () => {
      if (transitions.get(el) !== state) return;
      clearTimeout(state.timer);
      transitions.delete(el);
      animation.cancel();
      done();
    };
    state.timer = setTimeout(finish, ms + 50);
    transitions.set(el, state);
    animation.finished.then(finish, () => {});
  }

  function sortable(component, list) {
    let dragged, handle;
    const items = () => [...list.children].filter(el => el.hasAttribute("live:sort:item") && ownerOf(el) === component.el);
    const itemOf = target => items().find(el => el === target || el.contains(target));
    const prepare = () => {
      for (const item of items()) {
        item.draggable = true;
        const focus = item.querySelector('[live\\:sort\\:handle]') || item;
        if (!focus.hasAttribute("tabindex")) focus.tabIndex = 0;
        if (!focus.hasAttribute("aria-label")) focus.setAttribute("aria-label", "Reorder item with Arrow Up and Arrow Down");
      }
    };
    const move = (item, position) => {
      const all = items(), before = all.indexOf(item);
      if (before < 0 || position === before || position < 0 || position >= all.length) return;
      list.insertBefore(item, position > before ? all[position].nextSibling : all[position]);
      const call = parseCall(list.getAttribute("live:sort"));
      component.commit([{ method: call.method, params: [item.getAttribute("live:sort:item"), position] }]);
    };
    const handlers = {
      pointerdown: event => { handle = event.target.closest('[live\\:sort\\:handle]'); },
      dragstart: event => {
        const item = itemOf(event.target);
        if (!item || item.querySelector('[live\\:sort\\:handle]') && !item.contains(handle)) { event.preventDefault(); return; }
        dragged = item;
        event.dataTransfer.effectAllowed = "move";
        event.dataTransfer.setData("text/plain", item.getAttribute("live:sort:item"));
      },
      dragover: event => { if (dragged && itemOf(event.target)) { event.preventDefault(); event.dataTransfer.dropEffect = "move"; } },
      drop: event => { const target = itemOf(event.target); if (dragged && target) { event.preventDefault(); move(dragged, items().indexOf(target)); } dragged = handle = null; },
      dragend: () => { dragged = handle = null; },
      keydown: event => {
        const item = itemOf(event.target);
        if (!item || !["ArrowUp", "ArrowDown"].includes(event.key) || event.target !== (item.querySelector('[live\\:sort\\:handle]') || item)) return;
        event.preventDefault();
        move(item, items().indexOf(item) + (event.key === "ArrowUp" ? -1 : 1));
        event.target.focus();
      },
    };
    prepare();
    const observer = new MutationObserver(prepare);
    observer.observe(list, { childList: true, subtree: true });
    for (const [name, handler] of Object.entries(handlers)) list.addEventListener(name, handler);
    return () => { observer.disconnect(); for (const [name, handler] of Object.entries(handlers)) list.removeEventListener(name, handler); };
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
    for (let el = event.target; el && el.nodeType === 1; el = el._x_teleportBack?.parentElement ?? el.parentElement) {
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
    currentLinks();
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

  document.addEventListener("alpine:initialized", () => {
    for (const component of components.values()) for (const [template, nodes] of component.teleports)
      for (const node of nodes) if (node.nodeType === 1) { delete node._x_ignore; Alpine.addScopeToNode(node, {}, template); Alpine.initTree(node); }
  });
  document.addEventListener("live:navigated", currentLinks);
  window.addEventListener("popstate", currentLinks);
  new MutationObserver(() => {
    for (const component of components.values()) {
      if (!component.el.isConnected) component.destroy();
      else for (const el of component.mounts.keys()) if (!el.isConnected) component.discard(el);
    }
  }).observe(document.documentElement, { childList: true, subtree: true });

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
  if (window.Alpine) magic(window.Alpine); else document.addEventListener("alpine:init", () => magic(window.Alpine));

  document.dispatchEvent(new CustomEvent("live:init"));
  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", () => init(document.body));
  else init(document.body);
})();
