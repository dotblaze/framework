// Toasts: server-rendered [data-fi-notification] elements are moved into the .fi-no stack and closed after data-duration ms.
// An id is shown once per page (and flashed ids once per session), so live re-renders and the next page don't repeat it.
// Live components can show one at once with Dispatch("panel-notification", notification.ToArray()); broadcasts arrive the same way.
window.PanelNotifications ??= (() => {
    const shown = new Set();
    const sessionKey = 'fi-shown-notifications';
    const seen = () => { try { return JSON.parse(sessionStorage.getItem(sessionKey) || '[]'); } catch { return []; } };
    const remember = id => { try { sessionStorage.setItem(sessionKey, JSON.stringify([...seen(), id].slice(-50))); } catch { } };
    const icons = {};
    const stack = () => {
        let element = document.querySelector('.fi-no');
        if (!element) { element = document.createElement('div'); element.className = 'fi-no'; element.setAttribute('role', 'region'); element.setAttribute('aria-label', 'Notifications'); document.body.append(element); }
        return element;
    };

    function close(toast) {
        if (!toast || toast.classList.contains('fi-leaving')) return;
        toast.classList.add('fi-leaving');
        setTimeout(() => toast.remove(), 200);
    }
    function schedule(toast) {
        const duration = toast.dataset.duration;
        if (!duration || duration === 'persistent') return;
        let timer = setTimeout(() => close(toast), Number(duration));
        toast.addEventListener('mouseenter', () => clearTimeout(timer));
        toast.addEventListener('mouseleave', () => { timer = setTimeout(() => close(toast), 2000); });
    }
    function collect() {
        const container = stack();
        const flashed = seen();
        for (const toast of document.querySelectorAll('[data-fi-notification]')) {
            if (toast._fiCollected) continue;
            const id = toast.dataset.fiNotification;
            const inStack = toast.parentElement === container;
            const isStatus = id.startsWith('status-');
            if (shown.has(id) || !isStatus && !inStack && flashed.includes(id)) { if (!inStack) toast.remove(); continue; }
            if (inStack && flashed.includes(id) && !isStatus) { toast.remove(); continue; }
            shown.add(id);
            if (!isStatus) remember(id);
            toast._fiCollected = true;
            if (!inStack) container.append(toast);
            schedule(toast);
        }
    }

    function text(tag, className, value) { const element = document.createElement(tag); element.className = className; element.textContent = value; return element; }
    const safeName = value => typeof value === 'string' && /^[a-z][a-z0-9-]*$/.test(value) ? value : null;
    const safeUrl = value => typeof value === 'string' && (/^\/(?![\/\\])/.test(value) || /^https?:\/\//i.test(value)) ? value : null;
    // Status and close icons are cloned from the hidden templates the layout renders.
    const template = name => safeName(name) && document.querySelector(`.fi-no-icon-templates [data-icon="${name}"] svg`)?.cloneNode(true);
    const iconFor = data => template(data.status);
    /** Shows a notification from Notification.ToArray() data (title, body, status, color, duration, actions). */
    function show(data) {
        if (!data || typeof data !== 'object') return;
        const id = typeof data.id === 'string' && /^[A-Za-z0-9_-]{1,64}$/.test(data.id) ? data.id : 'js-' + Math.random().toString(36).slice(2);
        if (shown.has(id)) return;
        const status = ['success', 'danger', 'warning', 'info'].includes(data.status) ? data.status : null;
        const toast = document.createElement('div');
        toast.className = 'fi-no-notification' + (status ? ' fi-status-' + status : '') + (safeName(data.color) ? ' fi-colored fi-color-' + data.color : '');
        toast.setAttribute('role', 'status');
        toast.dataset.fiNotification = id;
        toast.dataset.duration = typeof data.duration === 'number' ? String(data.duration) : 'persistent';
        const icon = iconFor(data);
        if (icon) { const wrap = document.createElement('span'); wrap.className = 'fi-no-notification-icon fi-color-' + (safeName(data.iconColor) ?? status ?? 'gray'); wrap.append(icon); toast.append(wrap); }
        const main = document.createElement('div'); main.className = 'fi-no-notification-main';
        if (data.title) main.append(text('span', 'fi-no-notification-title', String(data.title)));
        if (data.body) main.append(text('p', 'fi-no-notification-body', String(data.body)));
        const actions = document.createElement('div'); actions.className = 'fi-no-notification-actions';
        for (const action of Array.isArray(data.actions) ? data.actions : []) {
            const url = safeUrl(action?.url);
            if (!url) continue;
            const link = text('a', action.view === 'button' ? 'fi-btn fi-btn-sm' : 'fi-link fi-link-primary', String(action.label ?? action.name ?? 'Open'));
            link.href = url;
            if (action.shouldOpenUrlInNewTab) { link.target = '_blank'; link.rel = 'noopener'; }
            actions.append(link);
        }
        if (actions.childElementCount) main.append(actions);
        toast.append(main);
        const button = document.createElement('button');
        button.type = 'button'; button.className = 'fi-icon-btn fi-no-notification-close-btn'; button.setAttribute('aria-label', 'Close notification'); button.dataset.panelDismiss = '';
        const closeIcon = template('close');
        if (closeIcon) button.append(closeIcon); else button.textContent = '×';
        toast.append(button);
        shown.add(id);
        toast._fiCollected = true;
        stack().append(toast);
        schedule(toast);
    }

    function connectBroadcasts() {
        if (document.body?.dataset.fiBroadcast !== 'true' || !window.DotBlazeEcho || !window.signalR) return;
        window.Echo ??= new DotBlazeEcho();
        if (window.Echo._fiPanel) return;
        window.Echo._fiPanel = true;
        window.Echo.notification(n => {
            if (n?.data?.format === 'filament' && !n.data.refresh) show(n.data);
            window.Live?.dispatch('panel-database-notifications-sent', n);
        });
    }

    window.addEventListener('panel-notification', event => show(event.detail?.data ?? event.detail));
    new MutationObserver(collect).observe(document.documentElement, { childList: true, subtree: true });
    const start = () => { collect(); connectBroadcasts(); };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start); else start();
    window.addEventListener('load', connectBroadcasts);
    return { show, close, collect };
})();
