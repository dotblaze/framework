(() => {
    let active, returnFocus;
    function sync() {
        if (active && !active.isConnected) {
            if (returnFocus?.isConnected) returnFocus.focus();
            active = returnFocus = null;
        }
        const dialog = document.querySelector('dialog[data-panel-dialog]');
        if (!dialog || dialog.open) return;
        returnFocus = document.activeElement;
        active = dialog;
        dialog.addEventListener('cancel', event => {
            event.preventDefault();
            dialog.querySelector('[data-panel-cancel]')?.click();
        });
        dialog.showModal();
    }
    new MutationObserver(sync).observe(document.body, { childList: true, subtree: true });
    sync();
})();
document.addEventListener('click', event => {
    const dismiss = event.target.closest?.('[data-panel-dismiss]');
    if (dismiss) dismiss.closest('[role="status"]')?.setAttribute('hidden', '');
    for (const menu of document.querySelectorAll('details.account[open]')) {
        if (!menu.contains(event.target)) menu.removeAttribute('open');
    }
});
