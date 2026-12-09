import "./dialogs.js";
import "./media.js";
import "./30-forms.js";
import "./maps-loader.js";
import "./35-schemas.js";
import "./40-tables.js";
import "./60-widgets.js";
import "./80-actions.js";

// Lazy widgets retain their declared identity and authorization on the server.
const pendingWidgets = new WeakSet();
const widgets = new IntersectionObserver(entries => {
    for (const entry of entries) if (entry.isIntersecting) {
        widgets.unobserve(entry.target);
        const root = entry.target.closest('[live\\:id]');
        window.Live?.find(root?.getAttribute('live:id'))?.commit([{ method: '$components_loadwidget', params: [entry.target.dataset.componentsLazy] }]);
    }
});
function lazyWidgets() {
    for (const element of document.querySelectorAll('[data-components-lazy]')) {
        if (pendingWidgets.has(element)) continue;
        pendingWidgets.add(element); widgets.observe(element);
    }
}
new MutationObserver(lazyWidgets).observe(document.documentElement, { childList: true, subtree: true });
lazyWidgets();

document.addEventListener('click', event => {
    const open = event.target.closest?.('[data-components-dialog-open]');
    if (open) document.getElementById(open.dataset.componentsDialogOpen)?.showModal();
    const close = event.target.closest?.('[data-components-dialog-close]');
    if (close) close.closest('dialog')?.close();
});
