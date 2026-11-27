// Telescope dashboard (uses window.Dashboard from /_dotblaze/dashboard.js).
const { el, get, post, del, number, ms, ago, date, json, pre, badge, table, card, props, tabs, toast, start } = Dashboard;

const types = [
  ["requests", "request", "Requests"], ["commands", "command", "Commands"], ["schedule", "schedule", "Schedule"],
  ["jobs", "job", "Jobs"], ["exceptions", "exception", "Exceptions"], ["logs", "log", "Logs"], ["queries", "query", "Queries"],
  ["events", "event", "Events"], ["mail", "mail", "Mail"], ["notifications", "notification", "Notifications"],
  ["cache", "cache", "Cache"], ["gates", "gate", "Gates"], ["http-client", "http-client", "HTTP Client"],
];
const byType = Object.fromEntries(types.map(([route, type, label]) => [type, { route, label }]));
const nav = document.getElementById("nav");
nav.replaceChildren(...types.map(([route, , label]) => el("a", { href: `#/${route}`, "data-route": route }, label)));

const status = s => badge(s, s >= 500 ? "bad" : s >= 400 ? "warn" : s >= 300 ? "info" : "ok");
const jobStatus = s => badge(s, { processed: "ok", failed: "bad", pending: "info", processing: "accent", released: "warn" }[s] ?? "");
const level = l => badge(l, { critical: "bad", error: "bad", warning: "warn", information: "info", debug: "", trace: "" }[l] ?? "");
const short = (text, n = 110) => text && text.length > n ? text.slice(0, n) + "…" : text ?? "";
const cls = name => (name ?? "").split(".").pop();
const tagList = tags => tags.length ? tags.map(t => el("a", { class: "tag", href: "#", onclick: e => { e.preventDefault(); filter.tag = t; location.hash = location.hash.split("/").slice(0, 2).join("/"); window.router.refresh(); } }, t)) : "–";

// What a row shows in a list, per type.
const columns = {
  request: [
    { label: "Verb", value: e => badge(e.content.method, "info") },
    { label: "Path", value: e => el("span", { class: "truncate" }, e.content.uri) },
    { label: "Status", value: e => status(e.content.response_status) },
    { label: "Duration", class: "num", value: e => ms(e.content.duration) },
  ],
  command: [
    { label: "Command", value: e => el("span", { class: "mono" }, [e.content.command, ...(e.content.arguments ?? [])].join(" ")) },
    { label: "Exit code", class: "num", value: e => badge(e.content.exit_code, e.content.exit_code === 0 ? "ok" : "bad") },
    { label: "Duration", class: "num", value: e => ms(e.content.duration) },
  ],
  schedule: [
    { label: "Task", value: e => e.content.description },
    { label: "Expression", value: e => el("span", { class: "mono" }, e.content.expression) },
    { label: "Status", value: e => e.content.exception ? badge("failed", "bad") : badge("done", "ok") },
    { label: "Duration", class: "num", value: e => ms(e.content.duration) },
  ],
  job: [
    { label: "Job", value: e => el("span", {}, cls(e.content.name), el("div", { class: "muted" }, `${e.content.queue} · ${e.content.connection}`)) },
    { label: "Status", value: e => jobStatus(e.content.status) },
  ],
  exception: [
    { label: "Type", value: e => el("span", {}, cls(e.content.class), el("div", { class: "muted truncate" }, e.content.message)) },
    { label: "#", class: "num", value: (e, data) => number(data?.occurrences?.[e.familyHash] ?? 1) },
  ],
  log: [
    { label: "Message", value: e => el("span", { class: "truncate" }, e.content.message) },
    { label: "Level", value: e => level(e.content.level) },
  ],
  query: [
    { label: "Query", value: e => el("span", { class: "mono truncate" }, e.content.sql) },
    { label: "Duration", class: "num", value: e => e.content.slow ? badge(ms(e.content.time), "bad") : ms(e.content.time) },
  ],
  event: [
    { label: "Name", value: e => el("span", { class: "mono" }, e.content.name) },
    { label: "", value: e => e.content.broadcast ? badge("broadcast", "info") : "" },
  ],
  mail: [
    { label: "Mailable", value: e => el("span", {}, e.content.subject, el("div", { class: "muted" }, cls(e.content.mailable) || "Notification")) },
    { label: "Recipients", value: e => short((e.content.to ?? []).join(", "), 60) },
  ],
  notification: [
    { label: "Notification", value: e => cls(e.content.notification) },
    { label: "Notifiable", value: e => e.content.notifiable },
    { label: "Channel", value: e => badge(e.content.channel, "info") },
  ],
  cache: [
    { label: "Key", value: e => el("span", { class: "mono truncate" }, e.content.key) },
    { label: "Action", value: e => badge(e.content.type, { hit: "ok", missed: "warn", set: "info", forget: "" }[e.content.type]) },
  ],
  gate: [
    { label: "Ability", value: e => e.content.ability },
    { label: "Result", value: e => badge(e.content.result, e.content.result === "allowed" ? "ok" : "bad") },
  ],
  "http-client": [
    { label: "Verb", value: e => badge(e.content.method, "info") },
    { label: "URI", value: e => el("span", { class: "truncate" }, e.content.uri) },
    { label: "Status", value: e => e.content.response_status ? status(e.content.response_status) : badge("failed", "bad") },
    { label: "Duration", class: "num", value: e => ms(e.content.duration) },
  ],
};
const happened = { label: "Happened", class: "nowrap num", value: e => el("span", { title: date(e.createdAt) }, ago(e.createdAt)) };
const open = e => location.hash = `#/${byType[e.type].route}/${e.uuid}`;

const filter = { tag: "" };
let recording = null;

async function header(title, extra) {
  if (recording === null) recording = (await get("status")).recording;
  const toggle = el("button", { class: "btn", "aria-pressed": String(!recording), onclick: async () => {
    recording = (await post("recording")).recording;
    toast(recording ? "Recording resumed" : "Recording paused");
    window.router.refresh();
  } }, recording ? "Pause recording" : "Resume recording");
  const clear = el("button", { class: "btn danger", onclick: async () => {
    if (!confirm("Delete all Telescope entries?")) return;
    await del("entries");
    toast("Entries deleted");
    window.router.refresh();
  } }, "Clear");
  return el("div", { class: "db-head" }, el("h1", {}, title), el("div", { class: "db-actions" }, extra ?? null, toggle, clear));
}

async function list(route) {
  const [, type, label] = types.find(t => t[0] === route);
  let data = await get(`entries?type=${type}&tag=${encodeURIComponent(filter.tag)}`);
  const cols = [...columns[type].map(c => ({ ...c, value: e => c.value(e, data) })), happened];
  const body = el("div");
  const render = () => body.replaceChildren(...[table(cols, data.entries, open, filter.tag ? `No ${label.toLowerCase()} tagged "${filter.tag}".` : `No ${label.toLowerCase()} recorded yet.`),
    data.more ? el("div", { style: "padding:12px 16px" }, el("button", { class: "btn small", onclick: async () => {
      const older = await get(`entries?type=${type}&tag=${encodeURIComponent(filter.tag)}&before=${data.entries.at(-1).id}`);
      data = { entries: [...data.entries, ...older.entries], occurrences: { ...data.occurrences, ...older.occurrences }, more: older.more };
      render();
    } }, "Load older entries")) : null].filter(Boolean));
  render();
  const search = el("input", { class: "search", type: "search", placeholder: "Search tag…", value: filter.tag, onkeydown: e => { if (e.key === "Enter") { filter.tag = e.target.value.trim(); window.router.refresh(); } } });
  return {
    refresh: false,
    node: el("div", {}, await header(label, [search, el("button", { class: "btn", onclick: () => window.router.refresh() }, "Refresh")]), card(label, body)),
  };
}

function preview(html) {
  return el("iframe", { class: "preview", sandbox: "", srcdoc: html });
}

function related(entries) {
  if (!entries.length) return null;
  const groups = types.map(([, type, label]) => [type, label, entries.filter(e => e.type === type)]).filter(([, , items]) => items.length);
  return card("Related entries", tabs(groups.map(([type, label, items]) => ({
    label: `${label} (${items.length})`,
    render: () => table([...columns[type], happened], items, open),
  }))));
}

function details(entry, occurrences) {
  const c = entry.content;
  const base = [["Time", date(entry.createdAt)]];
  const tagsRow = ["Tags", tagList(entry.tags)];
  switch (entry.type) {
    case "request": {
      const response = c.response && typeof c.response === "object" && "html" in c.response
        ? { label: "Response", render: () => el("div", {}, preview(c.response.html)) }
        : { label: "Response", render: () => json(c.response ?? "–") };
      return [
        card("Request", props([...base, ["Hostname", c.hostname], ["Method", badge(c.method, "info")], ["Controller action", el("span", { class: "mono" }, c.controller_action ?? "–")],
          ["Middleware", (c.middleware ?? []).join(", ") || "–"], ["Path", c.uri], ["Status", status(c.response_status)], ["Duration", ms(c.duration)],
          ["IP address", c.ip], ["Memory usage", `${c.memory} MB`], c.exception ? ["Exception", el("span", { class: "muted" }, c.exception)] : null, tagsRow])),
        card("Details", tabs([
          { label: "Payload", render: () => json(c.payload ?? {}) },
          { label: "Headers", render: () => json(c.headers ?? {}) },
          response,
          { label: "Response headers", render: () => json(c.response_headers ?? {}) },
          { label: "User", render: () => c.user ? json(c.user) : el("div", { class: "empty" }, "Guest") },
        ])),
      ];
    }
    case "exception":
      return [
        card(cls(c.class), props([...base, ["Type", el("span", { class: "mono" }, c.class)], ["Location", c.file ? `${c.file}:${c.line}` : "–"], ["Occurrences", number(occurrences)], ["Level", c.level], tagsRow])),
        card("Message", pre(c.message)),
        card("Stack trace", pre(c.trace)),
      ];
    case "query":
      return [
        card("Query", props([...base, ["Connection", c.connection], ["Duration", c.slow ? badge(ms(c.time), "bad") : ms(c.time)], tagsRow])),
        card("SQL", pre(c.sql)),
        card("Bindings", json(c.bindings ?? {})),
      ];
    case "log":
      return [
        card("Log", props([...base, ["Level", level(c.level)], ["Category", el("span", { class: "mono" }, c.category)], tagsRow])),
        card("Message", pre(c.message)),
        c.context ? card("Context", json(c.context)) : null,
        c.exception ? card("Exception", pre(c.exception)) : null,
      ];
    case "job":
      return [
        card(cls(c.name), props([...base, ["Job", el("span", { class: "mono" }, c.name)], ["Status", jobStatus(c.status)], ["Connection", c.connection], ["Queue", c.queue],
          ["Attempt", c.attempt ?? "–"], ["Duration", ms(c.duration)], c.delay ? ["Delay", `${c.delay} s`] : null, tagsRow])),
        c.exception ? card("Exception", el("div", {}, pre(c.exception.message), pre(c.exception.trace))) : null,
        card("Data", json(c.data ?? {})),
      ];
    case "mail":
      return [
        card(c.subject ?? "Mail", props([...base, ["Mailable", c.mailable ?? "–"], ["Mailer", c.mailer], ["From", (c.from ?? []).join(", ")], ["To", (c.to ?? []).join(", ")],
          (c.cc ?? []).length ? ["Cc", c.cc.join(", ")] : null, (c.bcc ?? []).length ? ["Bcc", c.bcc.join(", ")] : null, ["Subject", c.subject], tagsRow])),
        card("Message", tabs([
          c.html ? { label: "HTML", render: () => preview(c.html) } : null,
          c.text ? { label: "Text", render: () => pre(c.text) } : null,
          c.html ? { label: "Source", render: () => pre(c.html) } : null,
        ].filter(Boolean))),
      ];
    case "http-client":
      return [
        card("Request", props([...base, ["Method", badge(c.method, "info")], ["URI", c.uri], ["Status", c.response_status ? status(c.response_status) : badge("failed", "bad")],
          ["Duration", ms(c.duration)], c.error ? ["Error", c.error] : null, tagsRow])),
        card("Details", tabs([
          { label: "Payload", render: () => json(c.payload ?? {}) },
          { label: "Headers", render: () => json(c.headers ?? {}) },
          { label: "Response", render: () => json(c.response ?? "–") },
          { label: "Response headers", render: () => json(c.response_headers ?? {}) },
        ])),
      ];
    case "command":
      return [card("Command", props([...base, ["Command", el("span", { class: "mono" }, [c.command, ...(c.arguments ?? [])].join(" "))], ["Exit code", c.exit_code], ["Duration", ms(c.duration)], tagsRow]))];
    case "event":
      return [card("Event", props([...base, ["Name", el("span", { class: "mono" }, c.name)], ["Broadcast", c.broadcast ? "Yes" : "No"], tagsRow])), card("Payload", json(c.payload ?? {}))];
    default:
      return [card(byType[entry.type].label, props([...base, ...Object.entries(c).map(([k, v]) => [k, typeof v === "object" && v !== null ? json(v) : String(v ?? "–")]), tagsRow]))];
  }
}

async function show(route, uuid) {
  const data = await get(`entries/${uuid}`);
  const entry = data.entry;
  const label = byType[entry.type].label;
  return {
    refresh: false,
    node: el("div", {}, await header(label, el("a", { class: "btn", href: `#/${route}` }, "Back")), details(entry, data.occurrences), related(data.related)),
  };
}

window.router = start({
  main: document.getElementById("main"), nav, fallback: "requests",
  routes: [
    ...types.map(([route]) => [route, () => list(route)]),
    ...types.map(([route]) => [`${route}/:uuid`, p => show(route, p.uuid)]),
  ],
});
