export function download(file) {
  const bytes = Uint8Array.from(atob(file.content), char => char.charCodeAt(0));
  const url = URL.createObjectURL(new Blob([bytes], { type: file.contentType || "application/octet-stream" }));
  const link = document.createElement("a");
  link.href = url;
  link.download = file.name || "download";
  document.body.append(link);
  try { link.click(); } finally { link.remove(); setTimeout(() => URL.revokeObjectURL(url), 0); }
}
