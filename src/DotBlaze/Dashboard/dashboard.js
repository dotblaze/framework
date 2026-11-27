// Shared helpers of the Telescope, Pulse, and Horizon dashboards (no dependencies).
(function () {
  const meta = name => document.querySelector(`meta[name="${name}"]`)?.content ?? "";
  const base = meta("dashboard-base").replace(/\/$/, "");
  const token = meta("csrf-token");

  async function request(method, path, body) {
    const response = await fetch(`${base}/api/${path}`, {
      method,
      headers: { "Accept": "application/json", "Content-Type": "application/json", "RequestVerificationToken": token },
      body: body === undefined ? undefined : JSON.stringify(body),
      credentials: "same-origin",
    });
    if (!response.ok) throw new Error(`${method} ${path}: HTTP ${response.status}`);
    const text = await response.text();
    return text ? JSON.parse(text) : null;
  }

  // el("td", { class: "num", onclick: ... }, "text", childNode, [more]) — text is always escaped.
  function el(tag, attrs, ...children) {
    const node = document.createElement(tag);
    for (const [key, value] of Object.entries(attrs ?? {})) {
      if (value === undefined || value === null || value === false) continue;
      if (key.startsWith("on")) node.addEventListener(key.slice(2), value);
      else if (key === "html") node.innerHTML = value;
      else node.setAttribute(key, value === true ? "" : value);
    }
    for (const child of children.flat(Infinity)) {
      if (child === undefined || child === null || child === false) continue;
      node.append(child instanceof Node ? child : document.createTextNode(String(child)));
    }
    return node;
  }

  const number = n => n === null || n === undefined ? "–" : Number(n).toLocaleString();
  function ms(value) {
    if (value === null || value === undefined) return "–";
    if (value >= 60000) return `${(value / 60000).toFixed(1)} min`;
    if (value >= 1000) return `${(value / 1000).toFixed(2)} s`;
    return `${value >= 10 || Number.isInteger(value) ? Math.round(value) : Number(value).toFixed(2)} ms`;
  }
  function bytes(value) {
    if (value === null || value === undefined) return "–";
    const units = ["B", "KB", "MB", "GB", "TB"];
    let i = 0;
    while (value >= 1024 && i < units.length - 1) { value /= 1024; i++; }
    return `${value.toFixed(i === 0 ? 0 : 1)} ${units[i]}`;
  }
  // Timestamps are unix milliseconds.
  function ago(timestamp) {
    if (!timestamp) return "–";
    const seconds = Math.max(0, Math.round((Date.now() - timestamp) / 1000));
    if (seconds < 60) return `${seconds}s ago`;
    if (seconds < 3600) return `${Math.floor(seconds / 60)}m ago`;
    if (seconds < 86400) return `${Math.floor(seconds / 3600)}h ago`;
    return `${Math.floor(seconds / 86400)}d ago`;
  }
  const date = timestamp => timestamp ? new Date(timestamp).toLocaleString() : "–";

  // Pretty JSON with light syntax colouring; strings are escaped.
  function json(value) {
    const text = typeof value === "string" ? value : JSON.stringify(value, null, 2);
    const escaped = text.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
    const html = escaped.replace(/("(\\u[a-fA-F0-9]{4}|\\[^u]|[^\\"])*"(\s*:)?|\b(true|false|null)\b|-?\d+(?:\.\d*)?(?:[eE][+\-]?\d+)?)/g, match => {
      let cls = "j-num";
      if (/^"/.test(match)) cls = /:$/.test(match) ? "j-key" : "j-str";
      else if (/true|false|null/.test(match)) cls = "j-lit";
      return `<span class="${cls}">${match}</span>`;
    });
    return el("pre", { class: "code", html });
  }

  function pre(text) { return el("pre", { class: "code" }, text ?? ""); }

  // A small area chart of a series of numbers (null = no data).
  function spark(values, { width = 240, height = 40, kind = "" } = {}) {
    const svgns = "http://www.w3.org/2000/svg";
    const svg = document.createElementNS(svgns, "svg");
    svg.setAttribute("class", `spark ${kind}`);
    svg.setAttribute("viewBox", `0 0 ${width} ${height}`);
    svg.setAttribute("width", "100%");
    svg.setAttribute("height", height);
    svg.setAttribute("preserveAspectRatio", "none");
    // Missing values (null) before the first reading are left out; later ones repeat the previous reading.
    const first = values.findIndex(v => v !== null && v !== undefined);
    let last = 0;
    const points = values.map((v, i) => i < first || first < 0 ? null : (last = v ?? last));
    const max = Math.max(1, ...points.filter(v => v !== null));
    const step = points.length > 1 ? width / (points.length - 1) : width;
    const coords = points.map((v, i) => v === null ? null : [i * step, height - 2 - (v / max) * (height - 4)]).filter(Boolean);
    if (coords.length === 0) return svg;
    if (coords.length === 1) coords.push([width, coords[0][1]]);
    const line = coords.map(([x, y], i) => `${i ? "L" : "M"}${x.toFixed(1)},${y.toFixed(1)}`).join(" ");
    const area = `${line} L${coords.at(-1)[0].toFixed(1)},${height} L${coords[0][0].toFixed(1)},${height} Z`;
    for (const [cls, d] of [["area", area], ["line", line]]) {
      const path = document.createElementNS(svgns, "path");
      path.setAttribute("class", cls);
      path.setAttribute("d", d);
      svg.append(path);
    }
    const title = document.createElementNS(svgns, "title");
    title.textContent = `max ${number(Math.max(...points.filter(v => v !== null)))}`;
    svg.append(title);
    return svg;
  }

  function bar(fraction, kind = "") {
    const pct = Math.max(0, Math.min(100, fraction * 100));
    return el("div", { class: `bar ${kind}`, title: `${pct.toFixed(0)}%` }, el("span", { style: `width:${pct}%` }));
  }

  const badge = (text, kind = "") => el("span", { class: `badge ${kind}` }, text);

  // table([{ label, value: row => ..., class }], rows, row => onClick)
  function table(columns, rows, onClick, emptyText = "Nothing here yet.") {
    if (!rows || rows.length === 0) return el("div", { class: "empty" }, emptyText);
    return el("table", { class: "db" },
      el("thead", {}, el("tr", {}, columns.map(c => el("th", { class: c.class }, c.label)))),
      el("tbody", {}, rows.map(row => el("tr", { class: onClick ? "link" : undefined, onclick: onClick ? () => onClick(row) : undefined },
        columns.map(c => el("td", { class: c.class }, c.value(row)))))));
  }

  function card(title, body, { hint, actions, flush = true, cls = "" } = {}) {
    return el("section", { class: `card ${cls}` },
      el("div", { class: "card-head" }, el("h2", {}, title), hint ? el("span", { class: "hint" }, hint) : null, actions ?? null),
      el("div", { class: `card-body ${flush ? "flush" : ""}` }, body));
  }

  function props(pairs) {
    return el("dl", { class: "props" }, pairs.filter(p => p).flatMap(([k, v]) => [el("dt", {}, k), el("dd", {}, v ?? "–")]));
  }

  function tabs(items) {
    const content = el("div");
    const buttons = items.map((item, i) => el("button", {
      type: "button", class: i === 0 ? "active" : undefined,
      onclick: e => {
        for (const b of buttons) b.classList.remove("active");
        e.currentTarget.classList.add("active");
        content.replaceChildren(item.render());
      },
    }, item.label));
    if (items.length) content.append(items[0].render());
    return el("div", {}, el("div", { class: "tabs" }, buttons), content);
  }

  let toastTimer;
  function toast(text) {
    let node = document.querySelector(".toast");
    if (!node) { node = el("div", { class: "toast" }); document.body.append(node); }
    node.textContent = text;
    node.classList.add("show");
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => node.classList.remove("show"), 2200);
  }

  // Hash router: routes = [["jobs/:status", params => node], ...]; the handler returns a node or a promise of one.
  // Pages refresh every `interval` ms while visible (a handler can opt out by returning { node, refresh: false }).
  function start({ main, nav, routes, fallback, interval = 0 }) {
    let timer, current = 0;
    async function render(silent) {
      const hash = location.hash.replace(/^#\/?/, "") || fallback;
      const id = ++current;
      for (const [pattern, handler] of routes) {
        const names = [];
        const regex = new RegExp("^" + pattern.replace(/:(\w+)/g, (_, n) => { names.push(n); return "([^/]+)"; }) + "$");
        const match = hash.match(regex);
        if (!match) continue;
        const params = Object.fromEntries(names.map((n, i) => [n, decodeURIComponent(match[i + 1])]));
        for (const a of nav.querySelectorAll("a")) a.classList.toggle("active", hash === a.dataset.route || hash.startsWith(a.dataset.route + "/"));
        try {
          const result = await handler(params, { silent });
          if (id !== current) return;
          const node = result?.node ?? result;
          const refresh = result?.refresh ?? true;
          main.replaceChildren(node);
          clearTimeout(timer);
          if (interval && refresh) timer = setTimeout(() => { if (!document.hidden) render(true); else schedule(); }, interval);
        } catch (error) {
          if (id !== current) return;
          if (!silent) main.replaceChildren(el("div", { class: "card" }, el("div", { class: "empty" }, String(error.message ?? error))));
          clearTimeout(timer);
          if (interval) timer = setTimeout(() => render(true), interval);
        }
        return;
      }
      location.hash = "#/" + fallback;
    }
    function schedule() { clearTimeout(timer); timer = setTimeout(() => document.hidden ? schedule() : render(true), interval); }
    window.addEventListener("hashchange", () => render(false));
    document.addEventListener("visibilitychange", () => { if (!document.hidden && interval) render(true); });
    render(false);
    return { refresh: () => render(true) };
  }

  window.Dashboard = {
    base, get: path => request("GET", path), post: (path, body) => request("POST", path, body ?? {}), del: path => request("DELETE", path),
    el, number, ms, bytes, ago, date, json, pre, spark, bar, badge, table, card, props, tabs, toast, start,
  };
})();
