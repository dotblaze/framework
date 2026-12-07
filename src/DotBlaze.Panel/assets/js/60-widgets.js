// Chart widgets: <script type="application/json" data-fi-chart> holds the chart.js config written by ChartWidget.ConfigJson().
// chart.js loads on demand from {panel}/assets/vendor.chart.js. Charts redraw when the config changes (live re-render) or the theme switches.
(() => {
    const charts = new Map();
    let loading;
    function loadChartJs() {
        if (window.Chart) return Promise.resolve();
        loading ??= new Promise((resolve, reject) => {
            const script = document.createElement('script');
            script.src = (document.body.dataset.fiAssets || '') + '/vendor.chart.js';
            script.onload = resolve; script.onerror = reject;
            document.head.append(script);
        });
        return loading;
    }
    const css = name => getComputedStyle(document.documentElement).getPropertyValue(name).trim();
    const color = (name, shade) => normalize(css(`--${name}-${shade}`) || css(`--primary-${shade}`));
    const probe = document.createElement('canvas').getContext('2d');
    // Any CSS color → #rrggbb (via the canvas), then with an alpha suffix.
    function normalize(value) { probe.fillStyle = '#000'; probe.fillStyle = value; return probe.fillStyle; }
    function alpha(value, opacity) {
        const hex = normalize(value);
        return /^#[0-9a-f]{6}$/i.test(hex) ? hex + Math.round(opacity * 255).toString(16).padStart(2, '0') : value;
    }
    const sliceColors = ['primary', 'success', 'warning', 'danger', 'info', 'gray'];

    function build(config) {
        const dark = document.documentElement.classList.contains('dark');
        const radial = ['pie', 'doughnut', 'polarArea'].includes(config.type);
        const base = /^[a-z][a-z0-9-]*$/.test(config.color) ? config.color : 'primary';
        const datasets = (config.data?.datasets ?? []).map((dataset, index) => {
            const name = /^[a-z][a-z0-9-]*$/.test(dataset.fiColor ?? '') ? dataset.fiColor : index === 0 ? base : sliceColors[index % sliceColors.length];
            const result = { ...dataset };
            delete result.fiColor;
            if (radial) {
                const slices = (dataset.data ?? []).map((_, i) => color(i === 0 ? base : sliceColors[i % sliceColors.length], 500));
                result.backgroundColor ??= slices;
                result.borderColor ??= dark ? css('--gray-900') : '#fff';
            } else {
                result.borderColor ??= color(name, 500);
                result.backgroundColor ??= config.type === 'bar' ? color(name, 400) : alpha(color(name, 400), 0.1);
                result.pointBackgroundColor ??= color(name, 500);
                if (config.type === 'bar') result.borderRadius ??= 4;
            }
            return result;
        });
        const text = dark ? css('--gray-400') : css('--gray-500');
        const grid = dark ? 'rgba(255,255,255,0.08)' : css('--gray-200');
        const scales = radial || config.type === 'radar' ? undefined : {
            x: { grid: { display: false }, ticks: { color: text }, border: { display: false } },
            y: { grid: { color: grid }, ticks: { color: text, precision: 0 }, border: { display: false }, beginAtZero: true },
        };
        const defaults = {
            responsive: true, maintainAspectRatio: false, animation: { duration: 250 },
            plugins: { legend: { display: radial || datasets.length > 1, labels: { color: text, usePointStyle: true, boxWidth: 8 } } },
            elements: { line: { borderWidth: 2 }, point: { radius: 2, hoverRadius: 4 } },
        };
        if (scales) defaults.scales = scales;
        if (config.type === 'radar') defaults.scales = { r: { grid: { color: grid }, angleLines: { color: grid }, pointLabels: { color: text }, ticks: { display: false } } };
        return { type: config.type, data: { labels: config.data?.labels ?? [], datasets }, options: merge(defaults, config.options ?? {}) };
    }
    function merge(target, source) {
        for (const [key, value] of Object.entries(source)) {
            if (value && typeof value === 'object' && !Array.isArray(value) && typeof target[key] === 'object' && target[key] !== null) merge(target[key], value);
            else target[key] = value;
        }
        return target;
    }

    function render(force = false) {
        const scripts = [...document.querySelectorAll('script[data-fi-chart]')];
        for (const [script, state] of charts) if (!script.isConnected || !state.canvas.isConnected) { state.chart.destroy(); charts.delete(script); }
        if (!scripts.length) return;
        loadChartJs().then(() => {
            for (const script of scripts) {
                const json = script.textContent;
                const canvas = script.parentElement?.querySelector('canvas');
                if (!canvas) continue;
                let state = charts.get(script);
                if (state && state.json === json && !force && state.canvas === canvas) continue;
                let config;
                try { config = JSON.parse(json); } catch { continue; }
                state?.chart.destroy();
                Chart.getChart(canvas)?.destroy();
                const container = canvas.closest('.fi-wi-chart-canvas-ctn');
                if (container && !container.style.height) container.style.height = '16rem';
                charts.set(script, { json, canvas, chart: new Chart(canvas, build(config)) });
            }
        }).catch(error => console.error('[panel] chart.js could not load', error));
    }

    let queued = false;
    const schedule = () => { if (queued) return; queued = true; requestAnimationFrame(() => { queued = false; render(); }); };
    new MutationObserver(mutations => {
        if (mutations.some(m => m.target.nodeType === 1 && (m.target.matches?.('script[data-fi-chart]') || m.target.querySelector?.('script[data-fi-chart]')) || m.target.parentElement?.matches?.('script[data-fi-chart]'))) schedule();
    }).observe(document.documentElement, { childList: true, subtree: true, characterData: true });
    document.addEventListener('fi-theme-changed', () => render(true));
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', () => render()); else render();
})();
