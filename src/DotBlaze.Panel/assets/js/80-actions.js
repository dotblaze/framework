// Actions: ActionGroup dropdowns, modal click-away, bulk selection toolbar and action key bindings.
(() => {
    // Dropdowns: toggle, position (fixed, so table scrolling does not clip them), Esc / outside click, arrow keys.
    let open = null;
    function close(focusTrigger) {
        if (!open) return;
        const { panel, trigger } = open;
        panel.hidden = true; panel.removeAttribute('data-open');
        trigger.setAttribute('aria-expanded', 'false');
        if (focusTrigger && trigger.isConnected) trigger.focus();
        open = null;
    }
    function place(dropdown, trigger, panel) {
        const rect = trigger.getBoundingClientRect();
        const placement = dropdown.dataset.placement || 'bottom-end';
        const width = panel.offsetWidth, height = panel.offsetHeight;
        let left = placement.endsWith('end') ? rect.right - width : rect.left;
        let top = placement.startsWith('top') ? rect.top - height - 8 : rect.bottom + 8;
        if (top + height > innerHeight - 8 && rect.top - height - 8 > 8) top = rect.top - height - 8;
        if (top < 8) top = rect.bottom + 8;
        left = Math.max(8, Math.min(left, innerWidth - width - 8));
        panel.style.left = left + 'px'; panel.style.top = top + 'px';
    }
    function items(panel) { return [...panel.querySelectorAll('[role="menuitem"]')]; }
    function toggle(dropdown) {
        const trigger = dropdown.querySelector('.fi-dropdown-trigger'), panel = dropdown.querySelector('.fi-dropdown-panel');
        if (!trigger || !panel) return;
        const wasOpen = open?.panel === panel;
        close(false);
        if (wasOpen) return;
        panel.hidden = false; panel.setAttribute('data-open', '');
        trigger.setAttribute('aria-expanded', 'true');
        place(dropdown, trigger, panel);
        open = { dropdown, trigger, panel };
        items(panel)[0]?.focus();
    }
    document.addEventListener('click', event => {
        const trigger = event.target.closest?.('[data-fi-dropdown] .fi-dropdown-trigger');
        if (trigger) { event.preventDefault(); toggle(trigger.closest('[data-fi-dropdown]')); return; }
        if (open && event.target.closest?.('[role="menuitem"]') && open.panel.contains(event.target)) { close(false); return; }
        if (open && !open.panel.contains(event.target)) close(false);
    });
    document.addEventListener('keydown', event => {
        if (!open) return;
        const list = items(open.panel), index = list.indexOf(document.activeElement);
        if (event.key === 'Escape') { event.preventDefault(); event.stopPropagation(); close(true); }
        else if (event.key === 'ArrowDown') { event.preventDefault(); list[(index + 1) % list.length]?.focus(); }
        else if (event.key === 'ArrowUp') { event.preventDefault(); list[(index - 1 + list.length) % list.length]?.focus(); }
        else if (event.key === 'Tab') close(false);
    }, true);
    addEventListener('resize', () => close(false));
    addEventListener('scroll', event => { if (open && !open.panel.contains(event.target)) close(false); }, true);

    // Modals: clicking the backdrop closes them unless closeModalByClickingAway(false).
    document.addEventListener('mousedown', event => {
        const dialog = event.target;
        if (!(dialog instanceof HTMLDialogElement) || !dialog.matches('[data-fi-modal][open]') || dialog.dataset.closeOnClickAway === 'false') return;
        const rect = dialog.getBoundingClientRect();
        const inside = event.clientX >= rect.left && event.clientX <= rect.right && event.clientY >= rect.top && event.clientY <= rect.bottom;
        if (!inside) dialog.querySelector('[data-panel-cancel]')?.click();
    });

    // Bulk actions: shown while records are selected, with a count, select all and deselect all.
    const boxes = scope => [...scope.querySelectorAll('input[type="checkbox"][live\\:model="SelectedRecords"]')];
    function syncBulk(scope) {
        const bar = scope.querySelector('[data-fi-bulk]');
        if (!bar) return;
        const count = boxes(scope).filter(box => box.checked).length;
        bar.hidden = count === 0;
        const counter = bar.querySelector('[data-fi-bulk-count]'), noun = bar.querySelector('[data-fi-bulk-noun]');
        if (counter) counter.textContent = count;
        if (noun) noun.textContent = count === 1 ? 'record' : 'records';
    }
    const scopeOf = el => el.closest('.fi-ta') || document;
    document.addEventListener('change', event => {
        if (event.target.matches?.('input[type="checkbox"][live\\:model="SelectedRecords"]')) syncBulk(scopeOf(event.target));
        const all = event.target.closest?.('[data-fi-select-page]');
        if (all) setAll(scopeOf(all), all.checked);
    });
    function setAll(scope, checked) {
        for (const box of boxes(scope)) if (box.checked !== checked) { box.checked = checked; box.dispatchEvent(new Event('change', { bubbles: true })); }
        syncBulk(scope);
    }
    document.addEventListener('click', event => {
        const select = event.target.closest?.('[data-fi-select-all], [data-fi-deselect-all]');
        if (select) setAll(scopeOf(select), select.hasAttribute('data-fi-select-all'));
    });

    // Key bindings: data-fi-keybindings="mod+s ctrl+shift+p" clicks the action.
    document.addEventListener('keydown', event => {
        if (event.defaultPrevented || event.repeat) return;
        for (const el of document.querySelectorAll('[data-fi-keybindings]')) {
            for (const binding of el.dataset.fiKeybindings.split(' ')) {
                const parts = binding.split('+'), key = parts.pop();
                const mod = parts.includes('mod'), ctrl = parts.includes('ctrl') || (mod && !navigator.platform.startsWith('Mac'));
                const meta = parts.includes('meta') || (mod && navigator.platform.startsWith('Mac'));
                if (event.key.toLowerCase() !== key || event.ctrlKey !== ctrl || event.metaKey !== meta || event.altKey !== parts.includes('alt') || event.shiftKey !== parts.includes('shift')) continue;
                if (el.closest('[hidden]') || el.closest('dialog:not([open])')) continue;
                event.preventDefault(); el.click(); return;
            }
        }
    });
})();
