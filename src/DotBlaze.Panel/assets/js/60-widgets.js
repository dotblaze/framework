import { chartOptions, mountChart } from '../../../DotBlaze.UI/js/charts.js';

// Keep instances across Live updates so legend selection and series colors remain stable.
(() => {
    const charts = new Map();
    function render(force = false) {
        for (const [script, state] of charts) if (!script.isConnected || !state.host.isConnected) { state.cleanup(); charts.delete(script); }
        for (const script of document.querySelectorAll('script[data-fi-chart]')) {
            const host = script.parentElement.querySelector('[data-chart-host]');
            if (!host) continue;
            const json = script.textContent;
            let state = charts.get(script);
            if (state && state.host !== host) { state.cleanup(); charts.delete(script); state = null; }
            if (state?.json === json && !force) continue;
            const error = script.parentElement.parentElement.querySelector('[data-chart-error]');
            try {
                const config = JSON.parse(json), identity = state?.type === config.type ? state.identity : new Map();
                if (config.renderer !== 'echarts') throw new Error('Reload this page to update its chart configuration.');
                const options = chartOptions(config, script.closest('.db-components') || document.documentElement, identity);
                if (!state) { state = { ...mountChart(host), host, identity }; charts.set(script, state); }
                const selected = state.type === config.type ? state.instance.getOption()?.legend?.[0]?.selected : null;
                if (selected) options.legend = { ...options.legend, selected };
                state.instance.setOption(options, { notMerge: true }); state.json = json; state.type = config.type; state.identity = identity;
                error.textContent = '';
            } catch (e) {
                state?.instance.clear();
                error.textContent = 'Chart unavailable: ' + e.message;
            }
        }
    }
    let queued = false, forceNext = false;
    function schedule(force = false) {
        forceNext ||= force;
        if (queued) return;
        queued = true; requestAnimationFrame(() => { queued = false; const force = forceNext; forceNext = false; render(force); });
    }
    new MutationObserver(records => {
        if ([...charts.keys()].some(script => !script.isConnected)
            || records.some(record => record.target.matches?.('script[data-fi-chart]') || record.target.parentElement?.matches?.('script[data-fi-chart]')
                || [...record.addedNodes].some(node => node.matches?.('script[data-fi-chart]') || node.querySelector?.('script[data-fi-chart]')))) schedule();
    }).observe(document.documentElement, { subtree: true, childList: true, characterData: true });
    new MutationObserver(() => schedule(true)).observe(document.documentElement, { attributes: true, attributeFilter: ['class','data-fi-panel-theme'] });
    document.addEventListener('fi-theme-changed', () => schedule(true));
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', () => schedule()); else schedule();
})();
