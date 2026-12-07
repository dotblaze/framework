export async function readResponse(component, response) {
  if (!response.headers.get("Content-Type")?.includes("application/x-ndjson")) return response.json();
  const reader = component.reader = response.body.getReader(), decoder = new TextDecoder();
  let buffer = "", result;
  const line = raw => {
    if (!raw.trim()) return;
    const frame = JSON.parse(raw);
    if (frame.error) throw Object.assign(new Error(frame.error.message), { status: frame.error.status });
    if (frame.stream) component.stream(frame.stream);
    if (frame.result) result = frame.result;
  };
  try {
    while (!component.destroyed) {
      const { value, done } = await reader.read();
      buffer += decoder.decode(value, { stream: !done });
      let end;
      while ((end = buffer.indexOf("\n")) >= 0) { line(buffer.slice(0, end)); buffer = buffer.slice(end + 1); }
      if (done) { line(buffer); break; }
    }
    if (!result && !component.destroyed) throw new Error("[live] Stream ended without a result");
    return result;
  } finally { await reader.cancel().catch(() => {}); reader.releaseLock(); component.reader = null; }
}
