// Only visible map components load the optional map assets.
let module;
const mounted = new Map();
const observer = new IntersectionObserver(entries => {
    for (const entry of entries) if (entry.isIntersecting) {
        observer.unobserve(entry.target);
        mount(entry.target);
    }
});
async function mount(root) {
    try {
        if (!module) {
            const url = root.dataset.mapAssets;
            const css = document.createElement('link'); css.rel = 'stylesheet'; css.href = url + '/maps.css'; document.head.append(css);
            module = import(/* @vite-ignore */ url + '/maps.js');
        }
        const library = await module;
        if (!root.isConnected) return;
        mounted.set(root, library.mountMap(root));
    } catch {
        module = null;
        root.querySelector('[data-map-status]').textContent = 'Map could not be loaded. Reload the page to retry.';
    }
}
let queued = false;
function scan() {
    queued = false;
    for (const [root, instance] of mounted) {
        if (!root.isConnected) { observer.unobserve(root); instance?.destroy(); mounted.delete(root); }
        else instance?.sync();
    }
    for (const root of document.querySelectorAll('[data-db-map]')) if (!mounted.has(root)) {
        mounted.set(root, null); observer.observe(root);
    }
}
function schedule() { if (!queued) { queued = true; requestAnimationFrame(scan); } }
function start() {
    scan(); new MutationObserver(schedule).observe(document.body, { childList: true, subtree: true });
    window.Live?.hook?.('morph.updated', schedule);
}
if (!window.DotBlazeMaps) {
    window.DotBlazeMaps = { scan };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start, { once: true }); else start();
}
