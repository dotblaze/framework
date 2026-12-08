// Schemas: tabs, collapsible sections, wizard steps and copy buttons. Client state (open tab, collapsed section, wizard step)
// is kept by element id and re-applied after live updates morph the DOM back to the server's defaults.
(() => {
    const tabsState = new Map(), sectionState = new Map(), wizardState = new Map(), lastErrors = new Map();

    function selectTab(root, index, focus) {
        const tabs = [...root.querySelectorAll(':scope > .fi-tabs > [role="tab"]')];
        const panels = [...root.querySelectorAll(':scope > [role="tabpanel"]')];
        if (!tabs.length) return;
        index = Math.max(0, Math.min(index, tabs.length - 1));
        tabs.forEach((tab, i) => {
            const active = i === index;
            if (tab.classList.contains('fi-active') !== active) tab.classList.toggle('fi-active', active);
            if (tab.getAttribute('aria-selected') !== String(active)) tab.setAttribute('aria-selected', String(active));
            if (tab.getAttribute('tabindex') !== (active ? '0' : '-1')) tab.setAttribute('tabindex', active ? '0' : '-1');
        });
        panels.forEach((panel, i) => { if (panel.hidden !== (i !== index)) panel.hidden = i !== index; });
        if (focus) tabs[index].focus();
        return tabs[index];
    }

    function setCollapsed(section, collapsed) {
        const content = section.querySelector(':scope > .fi-section-content-ctn');
        const button = section.querySelector(':scope > .fi-section-header [data-fi-collapse]');
        if (content && content.hidden !== collapsed) content.hidden = collapsed;
        if (section.classList.contains('fi-collapsed') !== collapsed) section.classList.toggle('fi-collapsed', collapsed);
        if (button && button.getAttribute('aria-expanded') !== String(!collapsed)) button.setAttribute('aria-expanded', String(!collapsed));
    }

    function showStep(wizard, index) {
        const count = Number(wizard.dataset.fiWizardCount) || 0;
        index = Math.max(0, Math.min(index, count - 1));
        if (wizard.dataset.fiWizardStep !== String(index)) wizard.dataset.fiWizardStep = String(index);
        wizard.querySelectorAll(':scope > [data-fi-wizard-panel]').forEach(panel => {
            const hidden = Number(panel.dataset.fiWizardPanel) !== index;
            if (panel.hidden !== hidden) panel.hidden = hidden;
        });
        wizard.querySelectorAll(':scope > .fi-sc-wizard-header > [data-fi-wizard-header]').forEach(step => {
            const i = Number(step.dataset.fiWizardHeader);
            if (step.classList.contains('fi-active') !== (i === index)) step.classList.toggle('fi-active', i === index);
            if (step.classList.contains('fi-completed') !== (i < index)) step.classList.toggle('fi-completed', i < index);
            const button = step.querySelector('button');
            if (i === index) { if (button.getAttribute('aria-current') !== 'step') button.setAttribute('aria-current', 'step'); }
            else if (button.hasAttribute('aria-current')) button.removeAttribute('aria-current');
        });
        const footer = wizard.querySelector(':scope > .fi-sc-wizard-footer');
        const toggle = (selector, hidden) => { const el = footer?.querySelector(selector); if (el && el.hidden !== hidden) el.hidden = hidden; };
        toggle('[data-fi-wizard-previous]', index === 0);
        toggle('[data-fi-wizard-next]', index >= count - 1);
        toggle('[data-fi-wizard-submit-btn]', index < count - 1);
    }

    function apply() {
        for (const root of document.querySelectorAll('[data-fi-tabs]')) {
            let index = tabsState.get(root.id);
            const error = root.dataset.fiTabsError || undefined;
            if (lastErrors.get(root.id) !== error) { lastErrors.set(root.id, error); if (error !== undefined) { index = Number(error); tabsState.set(root.id, index); } }
            if (index === undefined) continue;
            selectTab(root, index, false);
        }
        for (const section of document.querySelectorAll('[data-fi-section="collapsible"]')) {
            if (sectionState.has(section.id)) setCollapsed(section, sectionState.get(section.id));
        }
        for (const wizard of document.querySelectorAll('[data-fi-wizard]')) {
            let index = wizardState.get(wizard.id);
            const error = wizard.dataset.fiWizardError || undefined;
            if (lastErrors.get(wizard.id) !== error) { lastErrors.set(wizard.id, error); if (error !== undefined) { index = Number(error); wizardState.set(wizard.id, index); } }
            if (index !== undefined) showStep(wizard, index);
        }
    }

    function persistTab(root, tab) {
        const key = root.dataset.fiTabsQuery;
        if (!key || !tab) return;
        const url = new URL(location.href);
        url.searchParams.set(key, tab.dataset.fiTab);
        history.replaceState(history.state, '', url);
    }

    document.addEventListener('click', event => {
        const target = event.target instanceof Element ? event.target : null;
        if (!target) return;
        const tab = target.closest('[role="tab"][data-fi-tab]');
        if (tab) {
            const root = tab.closest('[data-fi-tabs]');
            const index = [...root.querySelectorAll(':scope > .fi-tabs > [role="tab"]')].indexOf(tab);
            tabsState.set(root.id, index);
            persistTab(root, selectTab(root, index, false));
            return;
        }
        const toggle = target.closest('[data-fi-collapse], [data-fi-collapse-toggle]');
        if (toggle && (toggle.dataset.fiCollapse || toggle.dataset.fiCollapseToggle) && !target.closest('.fi-section-header-actions')) {
            const section = document.getElementById(toggle.dataset.fiCollapse || toggle.dataset.fiCollapseToggle);
            if (section) {
                const collapsed = !section.classList.contains('fi-collapsed');
                sectionState.set(section.id, collapsed);
                setCollapsed(section, collapsed);
            }
            return;
        }
        const wizard = target.closest('[data-fi-wizard]');
        if (wizard) {
            const current = Number(wizard.dataset.fiWizardStep) || 0;
            const go = index => { wizardState.set(wizard.id, index); showStep(wizard, index); wizard.scrollIntoView({ block: 'nearest' }); };
            if (target.closest('[data-fi-wizard-previous]')) return go(current - 1);
            if (target.closest('[data-fi-wizard-next]')) {
                if (wizard.dataset.fiWizardServer) return; // the live call validates and answers with panel-wizard-step
                const panel = wizard.querySelector(`:scope > [data-fi-wizard-panel="${current}"]`);
                const invalid = [...(panel?.querySelectorAll('input, select, textarea') ?? [])].find(input => !input.checkValidity());
                if (invalid) { invalid.reportValidity(); return; }
                return go(current + 1);
            }
            const header = target.closest('[data-fi-wizard-goto]');
            if (header) {
                const index = Number(header.dataset.fiWizardGoto);
                if (index < current || wizard.dataset.fiWizardSkippable) go(index);
                return;
            }
        }
        const copy = target.closest('[data-fi-copy]');
        if (copy) {
            const done = () => { copy.dataset.fiCopied = copy.dataset.fiCopyMessage || 'Copied!'; setTimeout(() => delete copy.dataset.fiCopied, 1500); };
            if (navigator.clipboard?.writeText) navigator.clipboard.writeText(copy.dataset.fiCopy).then(done, done); else done();
            return;
        }
        const expand = target.closest('[data-fi-expand-list]');
        if (expand) {
            expand.parentElement.querySelectorAll('.fi-in-text-list-more-item').forEach(item => { item.hidden = false; });
            expand.remove();
        }
    });

    document.addEventListener('keydown', event => {
        const tab = event.target instanceof Element && event.target.closest('[role="tab"][data-fi-tab]');
        if (!tab) return;
        const root = tab.closest('[data-fi-tabs]');
        const tabs = [...root.querySelectorAll(':scope > .fi-tabs > [role="tab"]')];
        const vertical = root.classList.contains('fi-vertical');
        let index = tabs.indexOf(tab);
        const keys = { ArrowRight: 1, ArrowLeft: -1, ...(vertical ? { ArrowDown: 1, ArrowUp: -1 } : {}) };
        if (event.key in keys) index = (index + keys[event.key] + tabs.length) % tabs.length;
        else if (event.key === 'Home') index = 0;
        else if (event.key === 'End') index = tabs.length - 1;
        else return;
        event.preventDefault();
        tabsState.set(root.id, index);
        persistTab(root, selectTab(root, index, true));
    });

    window.addEventListener('panel-wizard-step', event => {
        const { wizard: id, step, component, form } = event.detail ?? {};
        for (const wizard of document.querySelectorAll('[data-fi-wizard]')) {
            if (wizard.dataset.fiWizard !== id) continue;
            if (component && wizard.closest('[live\\:id]')?.getAttribute('live:id') !== component) continue;
            if (form && wizard.dataset.componentsForm !== form) continue;
            wizardState.set(wizard.id, step);
            showStep(wizard, step);
        }
    });

    let scheduled = false;
    new MutationObserver(() => {
        if (scheduled) return;
        scheduled = true;
        queueMicrotask(() => { scheduled = false; apply(); });
    }).observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: ['hidden', 'class', 'data-fi-wizard-step', 'data-fi-tabs-error', 'data-fi-wizard-error'] });
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', apply); else apply();
})();
