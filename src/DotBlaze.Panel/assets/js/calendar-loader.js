// Calendar code is downloaded only when a calendar widget becomes visible.
let library;
const mounted = new Map();
const visible = new IntersectionObserver(entries => {
    for (const entry of entries) if (entry.isIntersecting) { visible.unobserve(entry.target); mount(entry.target); }
});
async function mount(root) {
    try {
        if (!library) {
            const base = root.dataset.calendarAssets;
            const css = document.createElement('link'); css.rel = 'stylesheet'; css.href = base + '/calendar.css'; document.head.append(css);
            library = import(/* @vite-ignore */ base + '/calendar.js');
        }
        const module = await library;
        if (root.isConnected) mounted.set(root, module.mountCalendar(root));
    } catch {
        library = null;
        if (root.isConnected) root.querySelector('[data-calendar-status]').textContent = 'Calendar could not be loaded. Reload the page to retry.';
    }
}
let queued = false;
function scan() {
    queued = false;
    for (const [root, instance] of mounted) {
        if (!root.isConnected) { visible.unobserve(root); instance?.destroy(); mounted.delete(root); }
        else instance?.sync();
    }
    for (const root of document.querySelectorAll('[data-db-calendar]')) if (!mounted.has(root)) { mounted.set(root, null); visible.observe(root); }
}
function schedule() { if (!queued) { queued = true; requestAnimationFrame(scan); } }
function start() {
    scan(); new MutationObserver(schedule).observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ['data-calendar-revision'] });
    window.Live?.hook?.('morph.updated', schedule);
}
if (!window.DotBlazeCalendars) {
    window.DotBlazeCalendars = { scan };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start, { once: true }); else start();
}
