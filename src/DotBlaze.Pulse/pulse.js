// Pulse dashboard (uses window.Dashboard from /_dotblaze/dashboard.js).
const { el, get, number, ms, bytes, ago, spark, bar, badge, table, card, start } = Dashboard;

const periods = [["1h", "1 hour"], ["6h", "6 hours"], ["24h", "24 hours"], ["7d", "7 days"]];
let period = "1h";
try { period = localStorage.getItem("pulse:period") || "1h"; } catch { /* storage unavailable */ }

const mb = value => bytes(value * 1024 * 1024);
const kind = pct => pct >= 90 ? "bad" : pct >= 70 ? "warn" : "ok";
const short = (text, n = 120) => text && text.length > n ? text.slice(0, n) + "…" : text ?? "";
const cls = name => (name ?? "").split(".").pop();

function servers(list) {
  if (!list.length) return card("Servers", el("div", { class: "empty" }, "No server data yet. The web app records its server every 15 seconds; run ",
    el("code", {}, "dotblaze pulse:check"), " on servers without it."), { cls: "span-all" });
  return card("Servers", table([
    { label: "Server", value: s => el("span", {}, el("span", { class: `dot ${s.online ? "ok" : "bad"}` }), s.name, s.online ? null : el("div", { class: "muted" }, `offline since ${ago(s.updatedAt)}`)) },
    { label: "CPU", value: s => el("div", { style: "min-width:160px" }, el("div", { style: "display:flex;justify-content:space-between" }, el("b", {}, `${s.cpu}%`)), spark(s.cpuSeries, { height: 28, kind: kind(s.cpu) })) },
    { label: "Memory", value: s => el("div", { style: "min-width:180px" }, el("div", {}, el("b", {}, mb(s.memoryUsed)), el("span", { class: "muted" }, ` / ${mb(s.memoryTotal)}`)),
        spark(s.memorySeries, { height: 28, kind: kind(100 * s.memoryUsed / Math.max(1, s.memoryTotal)) })) },
    { label: "Storage", value: s => s.storage.map(d => el("div", { style: "margin-bottom:6px;min-width:160px" },
        el("div", { class: "muted" }, `${d.directory} · ${mb(d.used)} / ${mb(d.total)}`), bar(d.used / Math.max(1, d.total), kind(100 * d.used / Math.max(1, d.total))))) },
  ], list), { cls: "span-all", hint: "CPU and memory over the period" });
}

let usageMode = "requests";
function usage(data) {
  const labels = { requests: "Requests", slowRequests: "Slow requests", jobs: "Jobs dispatched" };
  const select = el("select", { class: "search", style: "min-width:0", onchange: e => { usageMode = e.target.value; window.router.refresh(); } },
    Object.entries(labels).map(([value, label]) => el("option", { value, selected: value === usageMode }, label)));
  const rows = data[usageMode];
  const max = Math.max(1, ...rows.map(r => r.count));
  return card("Application Usage", table([
    { label: "User", value: u => el("span", {}, u.name, u.extra ? el("div", { class: "muted truncate", style: "max-width:220px" }, u.extra) : null) },
    { label: labels[usageMode], class: "num", value: u => el("div", { style: "display:flex;align-items:center;gap:8px;justify-content:flex-end" }, el("div", { style: "width:80px" }, bar(u.count / max)), number(u.count)) },
  ], rows, null, "No users recorded in this period."), { actions: select });
}

function exceptions(rows) {
  return card("Exceptions", table([
    { label: "Type", value: e => el("span", {}, cls(e.type), el("div", { class: "muted mono" }, e.location ?? "")) },
    { label: "Latest", class: "nowrap num", value: e => ago(e.latest) },
    { label: "Count", class: "num", value: e => badge(number(e.count), "bad") },
  ], rows, null, "No exceptions in this period. 🎉"));
}

function slow(title, rows, threshold, first) {
  return card(title, table([
    first,
    { label: "Count", class: "num", value: r => number(r.count) },
    { label: "Slowest", class: "num", value: r => badge(ms(r.slowest), r.slowest >= threshold * 2 ? "bad" : "warn") },
  ], rows, null, `Nothing slower than ${ms(threshold)} in this period.`), { hint: `≥ ${ms(threshold)}` });
}

function queues(rows) {
  const colors = { queued: "info", processing: "", processed: "ok", released: "warn", failed: "bad" };
  return card("Queues", rows.length === 0 ? el("div", { class: "empty" }, "No queued jobs in this period.") :
    el("div", {}, rows.map(q => el("div", { style: "padding:12px 16px;border-bottom:1px solid var(--border)" },
      el("div", { style: "display:flex;justify-content:space-between;gap:10px;flex-wrap:wrap" }, el("b", {}, q.queue),
        el("div", { class: "legend" }, Object.entries(q.counts).map(([type, count]) => el("span", {}, badge(`${type} ${number(count)}`, colors[type]))))),
      el("div", { style: "margin-top:8px" }, spark(q.series.processed, { height: 34, kind: "ok" }), q.counts.failed ? spark(q.series.failed, { height: 20, kind: "bad" }) : null)))),
    { hint: "Processed per interval" });
}

function cache(data) {
  const total = data.hits + data.misses;
  const rate = total ? data.hits / total : 0;
  return card("Cache", el("div", {},
    el("div", { class: "stats" },
      el("div", { class: "stat" }, el("div", { class: "label" }, "Hits"), el("div", { class: "value" }, number(data.hits))),
      el("div", { class: "stat" }, el("div", { class: "label" }, "Misses"), el("div", { class: "value" }, number(data.misses))),
      el("div", { class: "stat" }, el("div", { class: "label" }, "Hit rate"), el("div", { class: "value" }, total ? `${(rate * 100).toFixed(1)}%` : "–"))),
    table([
      { label: "Key", value: k => el("span", { class: "mono truncate" }, k.key) },
      { label: "Hits", class: "num", value: k => number(k.hits) },
      { label: "Misses", class: "num", value: k => number(k.misses) },
    ], data.keys, null, "No cache reads in this period.")));
}

async function dashboard() {
  const d = await get(`dashboard?period=${period}`);
  const buttons = periods.map(([value, label]) => el("button", {
    class: "btn small", "aria-pressed": String(value === period),
    onclick: () => { period = value; try { localStorage.setItem("pulse:period", value); } catch { } window.router.refresh(); },
  }, label));
  return el("div", {},
    el("div", { class: "db-head" }, el("h1", {}, el("span", { class: "db-brand", style: "padding:0;font-size:20px" }, "Pulse")), el("div", { class: "db-actions" }, buttons)),
    el("div", { class: "grid" },
      servers(d.servers),
      usage(d.usage),
      exceptions(d.exceptions),
      queues(d.queues),
      slow("Slow Requests", d.slowRequests, d.thresholds.requests,
        { label: "Request", value: r => el("span", {}, badge(r.method, "info"), " ", el("span", { class: "mono" }, r.uri), r.action ? el("div", { class: "muted truncate" }, r.action) : null) }),
      slow("Slow Jobs", d.slowJobs, d.thresholds.jobs, { label: "Job", value: r => r.job }),
      slow("Slow Queries", d.slowQueries, d.thresholds.queries, { label: "Query", value: r => el("span", { class: "mono truncate", title: r.sql }, short(r.sql)) }),
      slow("Slow Outgoing Requests", d.slowOutgoing, d.thresholds.outgoing,
        { label: "Request", value: r => el("span", {}, badge(r.method, "info"), " ", el("span", { class: "mono truncate" }, r.uri)) }),
      cache(d.cache)));
}

window.router = start({
  main: document.getElementById("main"), nav: document.getElementById("nav"), fallback: "dashboard", interval: 10000,
  routes: [["dashboard", dashboard]],
});
