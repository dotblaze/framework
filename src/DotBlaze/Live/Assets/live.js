/*! DotBlaze live components | MIT License */
(() => {
  "use strict";
  const components = new Map();
  const token = () => document.querySelector('meta[name="live-token"]')?.content ?? "";
  const ownerOf = (el) => el.closest("[live\\:id]");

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
      this.chain = Promise.resolve();
      this.polls = [];
      this.debounces = {};
      this.accept(el.getAttribute("live:snapshot"), el.getAttribute("live:checksum"));
      el.removeAttribute("live:snapshot");
      el.removeAttribute("live:checksum");
      components.set(this.id, this);
      this.refresh();
      if (el.hasAttribute("live:lazy")) { el.removeAttribute("live:lazy"); this.commit([{ method: "__lazyLoad" }]); }
    }

    accept(snapshot, checksum) {
      this.snapshot = snapshot;
      this.checksum = checksum;
      const parsed = JSON.parse(snapshot);
      this.data = parsed.data;
      this.memo = parsed.memo;
    }

    get(name) { return name in this.pending ? this.pending[name] : this.data[name]; }
    set(name, value) { this.pending[name] = value; }

    // Queue a request: updates collected so far plus these calls. Requests per component run one at a time.
    commit(calls = [], extra = {}) {
      this.chain = this.chain.then(() => this.send(calls, extra)).catch(e => console.error("[live]", e));
      return this.chain;
    }

    async send(calls, extra) {
      const updates = this.pending;
      this.pending = {};
      const loading = this.loading(true, calls.map(c => c.method).concat(Object.keys(updates)), extra.form);
      let response;
      try {
        response = await fetch("/_live/update", {
          method: "POST",
          headers: { "Content-Type": "application/json", "Accept": "application/json", "RequestVerificationToken": token(), ...(window.DotBlazeSocketId ? { "X-Socket-ID": window.DotBlazeSocketId } : {}) },
          body: JSON.stringify({ snapshot: this.snapshot, checksum: this.checksum, updates, calls }),
        });
      } finally { loading(); }

      if (response.status === 419) { if (confirm("This page has expired. Refresh the page?")) location.reload(); return; }
      if (!response.ok) {
        const body = await response.text();
        window.dispatchEvent(new CustomEvent("live:error", { detail: { status: response.status, body, component: this } }));
        console.error(`[live] ${response.status}`, body);
        return;
      }
      const json = await response.json();
      if (json.snapshot) this.accept(json.snapshot, json.checksum);   // absent when the page's middleware redirects
      if (json.html != null) this.morph(json.html);
      const effects = json.effects ?? {};
      for (const d of effects.dispatches ?? []) Live.dispatch(d.name, d.data, d.to);
      if (effects.redirect) window.location.href = effects.redirect;
    }

    morph(html) {
      const root = this.el;
      morphdom(root, html, {
        onBeforeElUpdated(from, to) {
          if (from !== root && from.hasAttribute("live:id")) return false;   // a child component keeps itself
          if (from.isEqualNode(to)) return false;
          if (from === document.activeElement && "value" in from && from.type !== "file") to.value = from.value;
          return true;
        },
        onNodeAdded(node) { if (node.nodeType === 1) init(node); return node; },
        onBeforeNodeDiscarded(node) {
          if (node.nodeType === 1) for (const el of [node, ...node.querySelectorAll("[live\\:id]")]) components.get(el.getAttribute("live:id"))?.destroy();
          return true;
        },
      });
      this.refresh();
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
    }

    ownElements() { return [this.el, ...this.el.querySelectorAll("*")].filter(el => ownerOf(el) === this.el); }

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

    destroy() { this.polls.forEach(clearInterval); components.delete(this.id); }
  }

  function readValue(el) {
    if (el.type === "checkbox") return el.checked;
    if (el.type === "radio") return el.checked ? el.value : undefined;
    if (el.tagName === "SELECT" && el.multiple) return [...el.selectedOptions].map(o => o.value);
    return el.value;
  }

  function writeValue(el, value) {
    if (value === undefined || el.type === "file") return;
    if (el.type === "checkbox") el.checked = !!value;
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
    const value = readValue(el);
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
    const body = new FormData();
    for (const file of el.files) body.append("files", file);
    // The component's signed snapshot: the server checks it and the page's middleware before storing anything.
    body.append("snapshot", component.snapshot);
    body.append("checksum", component.checksum);
    const done = component.loading(true, [name]);
    try {
      const response = await fetch("/_live/upload", { method: "POST", headers: { "RequestVerificationToken": token() }, body });
      const json = await response.json();
      if (!response.ok) {
        window.dispatchEvent(new CustomEvent("live:upload-error", { detail: { name, message: json.message } }));
        return;
      }
      if (json.effects?.redirect) { window.location.href = json.effects.redirect; return; }   // the page's middleware said no
      component.set(name, el.multiple ? json.tokens : json.tokens[0]);
    } finally { done(); }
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
  };

  for (const type of ["click", "submit", "keydown", "dblclick"]) document.addEventListener(type, e => onEvent(type, e));
  for (const type of ["input", "change", "focusout"]) document.addEventListener(type, e => onModel(type, e));

  // Alpine bridge: $live.count, $live.count = 5 (sent with the next request), $live.Increment(), $live.$refresh().
  const magic = (Alpine) => Alpine.magic("live", el => {
    const owner = ownerOf(el);
    const component = owner && components.get(owner.getAttribute("live:id"));
    if (!component) return undefined;
    return new Proxy({}, {
      get: (_, prop) => {
        if (prop === "$refresh") return () => component.commit([{ method: "$refresh" }]);
        if (prop === "$commit") return () => component.commit();
        if (typeof prop === "string" && prop in component.data) return component.get(prop);
        return (...params) => component.commit([{ method: prop, params }]);
      },
      set: (_, prop, value) => { component.set(prop, value); return true; },
    });
  });
  if (window.Alpine) magic(window.Alpine); else document.addEventListener("alpine:init", () => magic(window.Alpine));

  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", () => init(document.body));
  else init(document.body);
})();
