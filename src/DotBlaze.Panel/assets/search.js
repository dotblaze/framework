// Delegate to the current topbar so Live navigation can replace the shell.
(() => {
    if (window.dotBlazeSearchBound) return;
    window.dotBlazeSearchBound = true;
    let revision = 0, timer, previous;
    const dialog = () => document.querySelector('dialog[data-panel-search]');
    function open() {
        const template = document.querySelector('template[data-search-template]');
        if (!template || dialog()) return;
        const d = template.content.firstElementChild.cloneNode(true);
        template.after(d);
        previous = document.activeElement;
        d.querySelector('input').value = '';
        d.querySelector('[data-search-results]').replaceChildren();
        d.querySelector('[role=status]').textContent = 'Enter at least two characters.';
        d.addEventListener('close', () => {
            revision++;
            clearTimeout(timer);
            d.remove();
            previous?.focus();
        }, { once: true });
        d.showModal();
    }
    document.addEventListener('click', e => {
        if (e.target.closest('[data-open-search]')) open();
        if (e.target.closest('[data-close-search]')) dialog()?.close();
    });
    document.addEventListener('keydown', e => {
        const d = dialog();
        if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k'
            && document.querySelector('[data-open-search]') && !document.querySelector('dialog[open]')) {
            e.preventDefault();
            open();
            return;
        }
        if (!d) return;
        if (d.open && e.key === 'Escape') {
            e.preventDefault();
            d.close();
            return;
        }
        if (!d.open || !['ArrowDown', 'ArrowUp'].includes(e.key)) return;
        e.preventDefault();
        const items = [...d.querySelectorAll('input, a')];
        const i = items.indexOf(document.activeElement);
        items[(i + (e.key === 'ArrowDown' ? 1 : -1) + items.length) % items.length].focus();
    });
    document.addEventListener('input', e => {
        const d = dialog();
        if (!d?.open || e.target !== d.querySelector('input')) return;
        const term = e.target.value.trim(), id = ++revision;
        const list = d.querySelector('[data-search-results]'), status = d.querySelector('[role=status]');
        clearTimeout(timer);
        list.replaceChildren();
        status.textContent = term.length < 2 ? 'Enter at least two characters.' : 'Searching…';
        if (term.length < 2) return;
        timer = setTimeout(async () => {
            try {
                const response = await fetch(d.dataset.panelSearch + '?term=' + encodeURIComponent(term), { headers: { Accept: 'application/json' } });
                if (!response.ok) throw new Error();
                const hits = await response.json();
                if (id !== revision) return;
                status.textContent = hits.length ? hits.length + ' results' : 'No matching records.';
                for (const hit of hits) {
                    const link = document.createElement('a');
                    link.href = hit.url;
                    link.textContent = hit.resource + ' · ' + hit.title;
                    link.style.padding = '.65rem';
                    list.append(link);
                }
            } catch {
                if (id === revision) status.textContent = 'Search unavailable. Try again.';
            }
        }, 250);
    });
})();
