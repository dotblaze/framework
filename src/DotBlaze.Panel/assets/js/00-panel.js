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

// The panel shell: theme switcher, sidebar (drawer, collapse, groups), dropdowns and slide-overs.
window.FilamentPanel ??= (() => {
    const root = document.documentElement;
    const store = {
        get: (key, fallback) => { try { return localStorage.getItem(key) ?? fallback; } catch { return fallback; } },
        set: (key, value) => { try { localStorage.setItem(key, value); } catch { } },
    };
    const darkQuery = matchMedia('(prefers-color-scheme: dark)');

    function theme() { return document.body?.dataset.fiDarkMode === 'false' ? 'light' : store.get('theme', root.dataset.themeDefault || 'system'); }
    function applyTheme() {
        const mode = theme();
        root.classList.toggle('dark', mode === 'dark' || mode === 'system' && darkQuery.matches);
        for (const button of document.querySelectorAll('[data-fi-theme]')) {
            button.classList.toggle('fi-active', button.dataset.fiTheme === mode);
            button.setAttribute('aria-pressed', button.dataset.fiTheme === mode ? 'true' : 'false');
        }
        document.dispatchEvent(new CustomEvent('fi-theme-changed', { detail: { mode, dark: root.classList.contains('dark') } }));
    }
    function setTheme(mode) { store.set('theme', mode); applyTheme(); }
    darkQuery.addEventListener?.('change', () => theme() === 'system' && applyTheme());

    function collapsedGroups() { try { return JSON.parse(store.get('fi-collapsed-groups', 'null')); } catch { return null; } }
    function restore() {
        applyTheme();
        if (store.get('fi-sidebar-collapsed', 'false') === 'true') document.body.classList.add('fi-sidebar-collapsed');
        const groups = collapsedGroups();
        for (const group of document.querySelectorAll('.fi-sidebar-group.fi-collapsible')) {
            const collapsed = groups ? groups.includes(group.dataset.fiGroup) : group.classList.contains('fi-collapsed');
            group.classList.toggle('fi-collapsed', collapsed);
            group.querySelector('[data-fi-group-toggle]')?.setAttribute('aria-expanded', collapsed ? 'false' : 'true');
        }
    }
    function openSidebar(open) {
        document.body.classList.toggle('fi-sidebar-open', open);
        for (const button of document.querySelectorAll('[data-fi-sidebar-open]')) button.setAttribute('aria-expanded', open ? 'true' : 'false');
        if (open) document.querySelector('.fi-sidebar-nav a')?.focus({ preventScroll: true });
    }
    function slideOver(panel, open) {
        if (!panel) return;
        panel.hidden = !open;
        if (open) { panel._returnFocus = document.activeElement; panel.querySelector('[data-fi-close].fi-icon-btn, button, a')?.focus(); }
        else panel._returnFocus?.focus?.();
    }

    document.addEventListener('click', event => {
        const target = event.target;
        if (!(target instanceof Element)) return;
        const dismiss = target.closest('[data-panel-dismiss], [data-panel-close]');
        if (dismiss) window.PanelNotifications?.close(dismiss.closest('[role="status"]'));
        const theme = target.closest('[data-fi-theme]');
        if (theme) setTheme(theme.dataset.fiTheme);
        if (target.closest('[data-fi-sidebar-open]')) {
            if (document.body.classList.contains('fi-body-sidebar-fully-collapsible') && matchMedia('(min-width: 1024px)').matches) {
                document.body.classList.remove('fi-sidebar-collapsed'); store.set('fi-sidebar-collapsed', 'false');
            } else openSidebar(true);
        }
        if (target.closest('[data-fi-sidebar-close]')) openSidebar(false);
        if (target.closest('[data-fi-sidebar-collapse]')) {
            const collapsed = document.body.classList.toggle('fi-sidebar-collapsed');
            store.set('fi-sidebar-collapsed', collapsed ? 'true' : 'false');
        }
        const toggle = target.closest('[data-fi-group-toggle]');
        if (toggle) {
            const group = toggle.closest('.fi-sidebar-group');
            const collapsed = group.classList.toggle('fi-collapsed');
            toggle.setAttribute('aria-expanded', collapsed ? 'false' : 'true');
            store.set('fi-collapsed-groups', JSON.stringify([...document.querySelectorAll('.fi-sidebar-group.fi-collapsible.fi-collapsed')].map(g => g.dataset.fiGroup)));
        }
        const opener = target.closest('[data-fi-open]');
        if (opener) slideOver(document.getElementById(opener.dataset.fiOpen), true);
        if (target.closest('[data-fi-close]')) slideOver(target.closest('[data-fi-slide-over]'), false);
        // Close open dropdowns when clicking elsewhere (or on one of their links/buttons).
        for (const menu of document.querySelectorAll('details[data-fi-dropdown][open], details.account[open]')) {
            if (!menu.contains(target) || target.closest('.fi-dropdown-list-item, [data-fi-theme]') && !theme) menu.removeAttribute('open');
        }
    });
    document.addEventListener('keydown', event => {
        if (event.key !== 'Escape') return;
        for (const panel of document.querySelectorAll('[data-fi-slide-over]:not([hidden])')) slideOver(panel, false);
        for (const menu of document.querySelectorAll('details[data-fi-dropdown][open]')) { menu.removeAttribute('open'); menu.querySelector('summary')?.focus(); }
        if (document.body.classList.contains('fi-sidebar-open')) openSidebar(false);
    });
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', restore); else restore();
    document.addEventListener('live:navigated', restore);
    return { setTheme, theme, applyTheme, openSidebar };
})();
