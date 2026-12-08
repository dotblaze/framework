import { islandContext } from "../directives/live-island.js";
import { token } from "../request/index.js";

export async function upload(component, name, el) {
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
  await component.commit([], islandContext(component, el));
}
