const token = () => document.querySelector('meta[name="live-token"]')?.content ?? "";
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

export { request, token };
