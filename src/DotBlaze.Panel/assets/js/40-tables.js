// Tables: dropdowns, inline-editable columns, filter auto-apply, select all, copyable cells, clickable rows,
// collapsible groups and layout panels, and searchable filter options.
(() => {
    const componentOf = el => {
        const owner = el.closest('[live\\:id]');
        return owner && window.Live?.find(owner.getAttribute('live:id'));
    };

    // Close table dropdowns when clicking outside or pressing Escape.
    document.addEventListener('click', event => {
        for (const menu of document.querySelectorAll('details.fi-dropdown[open]')) {
            if (!menu.contains(event.target)) menu.removeAttribute('open');
        }
    });
    document.addEventListener('keydown', event => {
        if (event.key !== 'Escape') return;
        for (const menu of document.querySelectorAll('details.fi-dropdown[open]')) menu.removeAttribute('open');
    });

    // Inline-editable columns save through the component's UpdateColumnState(record, column, value).
    const save = el => {
        const component = componentOf(el);
        if (!component || el.disabled) return;
        const value = el.type === 'checkbox' ? (el.checked ? 'true' : 'false') : el.value;
        const table = el.closest('[data-component-table]')?.dataset.componentTable;
        component.commit([{ method: table ? '$components_cell' : 'UpdateColumnState', params: table ? [table, el.dataset.record, el.dataset.column, value] : [el.dataset.record, el.dataset.column, value] }]);
    };
    document.addEventListener('change', event => {
        const el = event.target;
        if (!(el instanceof Element)) return;
        if (el.matches('[data-fi-column-state]')) { save(el); return; }

        // Boolean filters keep "true" or "" in FilterValues.
        if (el.matches('[data-fi-ta-filter-bool]')) {
            const component = componentOf(el);
            component?.set(el.getAttribute('data-fi-ta-filter-bool'), el.checked ? 'true' : '');
        }
        // Filters apply on change unless the table defers them to "Apply filters".
        const form = el.closest('[data-fi-ta-filters]');
        if (form && form.getAttribute('data-fi-ta-filters') === 'live' && !el.matches('[data-fi-ta-options-search]')) {
            const component = componentOf(el);
            if (component) setTimeout(() => component.commit(), 0);
        }
    });
    document.addEventListener('keydown', event => {
        const el = event.target;
        if (event.key === 'Enter' && el instanceof HTMLInputElement && el.matches('[data-fi-column-state]')) { event.preventDefault(); el.blur(); }
    });

    // Select all records on the page.
    document.addEventListener('change', event => {
        const all = event.target;
        if (!(all instanceof HTMLInputElement) || !all.matches('[data-fi-ta-select-all]')) return;
        const table = all.closest('table');
        for (const box of table.querySelectorAll('tbody input[type=checkbox][live\\:model="SelectedRecords"]')) {
            if (box.checked === all.checked) continue;
            box.checked = all.checked;
            box.dispatchEvent(new Event('change', { bubbles: true }));
        }
    });

    // Copyable values, clickable rows, collapsible groups and panels.
    const copy = async el => {
        try { await navigator.clipboard.writeText(el.dataset.fiCopy); } catch { return; }
        el.setAttribute('data-fi-copied', el.dataset.fiCopyMessage || 'Copied!');
        setTimeout(() => el.removeAttribute('data-fi-copied'), 1500);
    };
    document.addEventListener('click', event => {
        const target = event.target instanceof Element ? event.target : null;
        if (!target) return;
        const copyable = target.closest('[data-fi-copy]');
        if (copyable) { event.preventDefault(); event.stopPropagation(); copy(copyable); return; }
        const group = target.closest('[data-fi-ta-group-toggle]');
        if (group) {
            const open = group.getAttribute('aria-expanded') !== 'true';
            group.setAttribute('aria-expanded', String(open));
            const key = group.getAttribute('data-fi-ta-group-toggle');
            for (const row of group.closest('tbody').querySelectorAll('tr[data-fi-ta-group]')) {
                if (row.getAttribute('data-fi-ta-group') === key) row.hidden = !open;
            }
            return;
        }
        const panel = target.closest('[data-fi-ta-panel-toggle]');
        if (panel) {
            const content = document.getElementById(panel.getAttribute('aria-controls'));
            const open = panel.getAttribute('aria-expanded') !== 'true';
            panel.setAttribute('aria-expanded', String(open));
            if (content) content.hidden = !open;
            return;
        }
        const row = target.closest('[data-fi-ta-url]');
        if (row && !target.closest('a, button, input, select, textarea, label, summary, [role=button]')) {
            if (event.metaKey || event.ctrlKey) window.open(row.dataset.fiTaUrl, '_blank', 'noopener');
            else window.location.href = row.dataset.fiTaUrl;
        }
    });
    document.addEventListener('keydown', event => {
        const el = event.target;
        if ((event.key === 'Enter' || event.key === ' ') && el instanceof Element && el.matches('[data-fi-copy]')) { event.preventDefault(); copy(el); }
    });

    // Searchable filter options (client-side).
    document.addEventListener('input', event => {
        const input = event.target;
        if (!(input instanceof HTMLInputElement) || !input.matches('[data-fi-ta-options-search]')) return;
        const term = input.value.trim().toLowerCase();
        for (const option of input.closest('[data-fi-ta-options]').querySelectorAll('[data-fi-ta-option]')) {
            option.hidden = term.length > 0 && !option.getAttribute('data-fi-ta-option').includes(term);
        }
    });
})();
