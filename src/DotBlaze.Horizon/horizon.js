// Horizon dashboard (uses window.Dashboard from /_dotblaze/dashboard.js).
const { el, get, post, del, number, ms, ago, date, json, pre, spark, badge, table, card, props, toast, start } = Dashboard;

const nav = document.getElementById("nav");
const links = [
  ["dashboard", "Dashboard"], ["metrics", "Metrics"], ["batches", "Batches"],
  ["jobs/pending", "Pending Jobs"], ["jobs/completed", "Completed Jobs"], ["failed", "Failed Jobs"],
];
nav.replaceChildren(...links.map(([route, label]) => el("a", { href: `#/${route}`, "data-route": route }, label, el("span", { class: "count", id: `count-${route.replace("/", "-")}` }))));

const statusBadge = status => ({
  running: badge("Active", "ok"), stopping: badge("Stopping", "warn"), inactive: badge("Inactive", "bad"),
  completed: badge("Completed", "ok"), failed: badge("Failed", "bad"), pending: badge("Pending", "info"), reserved: badge("Running", "accent"),
}[status] ?? badge(status));

const seconds = s => s === null || s === undefined ? "–" : s < 1 ? "< 1 s" : s < 60 ? `${Math.round(s)} s` : `${Math.round(s / 60)} min`;
const head = (title, ...actions) => el("div", { class: "db-head" }, el("h1", {}, title), el("div", { class: "db-actions" }, actions));

async function dashboard() {
  const [stats, workload, masters] = await Promise.all([get("stats"), get("workload"), get("masters")]);
  const tiles = [
    ["Status", statusBadge(stats.status)],
    ["Jobs per minute", number(stats.jobsPerMinute)],
    ["Jobs past hour", number(stats.recentJobs)],
    ["Failed jobs past 7 days", number(stats.failedJobs)],
    ["Supervisors", number(stats.supervisors)],
    ["Total processes", number(stats.processes)],
    ["Max wait time", stats.maxWait ? el("span", {}, seconds(stats.maxWait.seconds), el("div", { class: "label" }, stats.maxWait.queue)) : "–"],
    ["Max runtime", stats.maxRuntime ? el("span", {}, ms(stats.maxRuntime.ms), el("div", { class: "label" }, stats.maxRuntime.queue)) : "–"],
    ["Max throughput", stats.maxThroughput ? el("span", {}, number(stats.maxThroughput.count), el("div", { class: "label" }, stats.maxThroughput.queue)) : "–"],
  ];
  document.getElementById("count-failed").textContent = stats.failedJobs || "";
  return el("div", {},
    head("Dashboard"),
    card("Overview", el("div", { class: "stats" }, tiles.map(([label, value]) => el("div", { class: "stat" }, el("div", { class: "label" }, label), el("div", { class: "value" }, value))))),
    card("Current workload", table([
      { label: "Queue", value: w => el("span", {}, w.queue, " ", el("span", { class: "muted" }, w.connection)) },
      { label: "Jobs", class: "num", value: w => number(w.pending) },
      { label: "Processes", class: "num", value: w => number(w.processes) },
      { label: "Wait", class: "num", value: w => seconds(w.wait) },
    ], workload, null, "No queues found. Configure queue.manager.supervisors in config/queue.json.")),
    masters.length === 0
      ? card("Supervisors", el("div", { class: "empty" }, "No queue manager is running. Start one with ", el("code", {}, "dotblaze queue:manager"), "."))
      : masters.map(m => card(m.name, table([
          { label: "Supervisor", value: s => el("span", {}, s.name, " ", el("span", { class: "muted" }, `${s.connection ?? ""} · ${s.balance} balance`)) },
          { label: "Queues", value: s => s.queues.map(q => el("div", {}, q.name, el("span", { class: "muted" }, ` ${q.running}/${q.workers} workers`, q.pending !== null ? ` · ${number(q.pending)} pending` : ""))) },
          { label: "Processes", class: "num", value: s => `${s.processes} / ${s.maxProcesses}` },
        ], m.supervisors), { hint: `${m.environment} · started ${ago(m.startedAt)}`, actions: statusBadge(m.status) })),
  );
}

async function metrics() {
  const data = await get("metrics");
  return el("div", {},
    head("Metrics"),
    card("Throughput", el("div", { style: "padding:16px" }, spark(data.throughput, { height: 70 }),
      el("div", { class: "legend", style: "justify-content:space-between;margin-top:6px" }, el("span", {}, "60 minutes ago"), el("span", {}, `${number(data.throughput.reduce((a, b) => a + b, 0))} jobs`), el("span", {}, "now"))),
      { hint: "Completed jobs per minute" }),
    el("div", { class: "grid" },
      card("Jobs", table([
        { label: "Job", value: j => j.name },
        { label: "Count", class: "num", value: j => number(j.count) },
        { label: "Avg runtime", class: "num", value: j => ms(j.runtime) },
        { label: "Slowest", class: "num", value: j => ms(j.slowest) },
        { label: "Failed", class: "num", value: j => j.failed ? badge(number(j.failed), "bad") : "0" },
      ], data.jobs, null, "No jobs ran in the past hour."), { hint: "Past hour" }),
      card("Queues", table([
        { label: "Queue", value: q => q.queue },
        { label: "Throughput", class: "num", value: q => number(q.count) },
        { label: "Avg runtime", class: "num", value: q => ms(q.runtime) },
      ], data.queues, null, "No jobs ran in the past hour."), { hint: "Past hour" })),
  );
}

async function batches() {
  const data = await get("batches");
  return el("div", {}, head("Batches"), card("Batches", table([
    { label: "Batch", value: b => el("span", {}, b.name || el("span", { class: "muted" }, b.id)) },
    { label: "Status", value: b => b.cancelledAt ? badge("Cancelled", "warn") : b.finishedAt ? (b.failed ? badge("Finished with failures", "bad") : badge("Finished", "ok")) : badge("Pending", "info") },
    { label: "Progress", value: b => el("div", { style: "display:flex;align-items:center;gap:8px" }, Dashboard.bar(b.total ? (b.total - b.pending) / b.total : 1, b.failed ? "bad" : "ok"), el("span", { class: "muted" }, `${b.total - b.pending}/${b.total}`)) },
    { label: "Failed", class: "num", value: b => number(b.failed) },
    { label: "Created", class: "nowrap", value: b => ago(b.createdAt) },
  ], data.batches, null, "No batches yet.")));
}

let pages = { pending: 1, completed: 1, failed: 1 };
async function jobs({ status }) {
  const data = await get(`jobs/${status}?page=${pages[status] ?? 1}`);
  const title = status === "pending" ? "Pending Jobs" : "Completed Jobs";
  return el("div", {}, head(title), card(title, table([
    { label: "Job", value: j => el("span", {}, j.name, el("div", { class: "muted" }, `${j.queue} · ${j.connection}`)) },
    { label: "Status", value: j => statusBadge(j.status) },
    { label: "Attempts", class: "num", value: j => number(j.attempts) },
    { label: status === "pending" ? "Queued" : "Completed", class: "nowrap", value: j => ago(status === "pending" ? j.queuedAt : j.completedAt) },
    { label: "Runtime", class: "num", value: j => ms(j.runtime) },
  ], data.jobs, j => location.hash = `#/job/${j.uuid}`, `No ${status} jobs in the recent past.`)), pager(data, status));
}

function pager(data, key) {
  if (data.page <= 1 && !data.more) return null;
  return el("div", { class: "db-actions" },
    el("button", { class: "btn small", disabled: data.page <= 1, onclick: () => { pages[key] = data.page - 1; window.router.refresh(); } }, "Newer"),
    el("button", { class: "btn small", disabled: !data.more, onclick: () => { pages[key] = data.page + 1; window.router.refresh(); } }, "Older"));
}

async function job({ uuid }) {
  const data = await get(`job/${uuid}`);
  const j = data.job;
  return {
    refresh: j.status === "pending" || j.status === "reserved",
    node: el("div", {}, head(j.name),
      card("Job", props([
        ["ID", el("span", { class: "mono" }, j.uuid)], ["Status", statusBadge(j.status)], ["Queue", `${j.queue} (${j.connection})`],
        ["Attempts", number(j.attempts)], ["Tags", data.tags.length ? data.tags.map(t => el("span", { class: "tag" }, t)) : "–"],
        ["Queued", date(j.queuedAt)], ["Started", date(j.reservedAt)], j.completedAt ? ["Completed", date(j.completedAt)] : null,
        j.failedAt ? ["Failed", date(j.failedAt)] : null, ["Runtime", ms(j.runtime)],
      ])),
      data.exception ? card("Exception", pre(data.exception)) : null,
      card("Data", json(data.payload))),
  };
}

async function failed() {
  const data = await get(`failed?page=${pages.failed}`);
  return el("div", {},
    head("Failed Jobs", data.total ? el("button", { class: "btn", onclick: async () => {
      if (!confirm(`Retry all ${data.total} failed jobs?`)) return;
      const result = await post("failed/retry-all");
      toast(`${result.retried} jobs pushed back onto their queues`);
      window.router.refresh();
    } }, "Retry all") : null),
    card("Failed Jobs", table([
      { label: "Job", value: j => el("span", {}, j.name, el("div", { class: "muted truncate" }, j.exception)) },
      { label: "Queue", value: j => el("span", {}, j.queue, el("div", { class: "muted" }, j.connection)) },
      { label: "Failed", class: "nowrap", value: j => ago(j.failedAt) },
      { label: "", class: "num", value: j => el("button", { class: "btn small", onclick: async e => { e.stopPropagation(); await retry(j.id); } }, "Retry") },
    ], data.jobs, j => location.hash = `#/failed/${j.id}`, "No failed jobs. 🎉"), { hint: `${number(data.total)} in total` }),
    pager(data, "failed"));
}

async function retry(id) {
  const result = await post(`failed/${id}/retry`);
  toast(result.retried ? "Job pushed back onto its queue" : "The job was not found");
  if (location.hash.startsWith("#/failed/")) location.hash = "#/failed"; else window.router.refresh();
}

async function failedJob({ id }) {
  const j = await get(`failed/${id}`);
  return {
    refresh: false,
    node: el("div", {}, head(j.name,
        el("button", { class: "btn primary", onclick: () => retry(j.id) }, "Retry"),
        el("button", { class: "btn danger", onclick: async () => { if (!confirm("Delete this failed job?")) return; await del(`failed/${j.id}`); toast("Deleted"); location.hash = "#/failed"; } }, "Delete")),
      card("Job", props([
        ["ID", el("span", { class: "mono" }, j.uuid)], ["Queue", `${j.queue} (${j.connection})`], ["Failed", date(j.failedAt)],
        ["Tags", j.tags.length ? j.tags.map(t => el("span", { class: "tag" }, t)) : "–"],
      ])),
      card("Exception", pre(j.exception)),
      card("Data", json(j.payload))),
  };
}

window.router = start({
  main: document.getElementById("main"), nav, fallback: "dashboard", interval: 3000,
  routes: [
    ["dashboard", dashboard], ["metrics", metrics], ["batches", batches], ["jobs/:status", jobs],
    ["job/:uuid", job], ["failed", failed], ["failed/:id", failedJob],
  ],
});
