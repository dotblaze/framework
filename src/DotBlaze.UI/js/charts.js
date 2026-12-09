import * as echarts from 'echarts';

const palettes = {
    light: ['#257de0', '#f47230', '#00b894', '#f2a600', '#ee7fac', '#008a17', '#6a4ce2', '#ec4647'],
    dark: ['#338ced', '#e76624', '#00a888', '#d28e05', '#e24d8b', '#0aac23', '#9887ef', '#eb6263'],
};
const symbols = ['circle', 'rect', 'triangle', 'diamond', 'roundRect', 'pin', 'arrow', 'emptyCircle'];
const blocked = new Set(['__proto__', 'constructor', 'prototype']);
export function mergeOptions(target, source) {
    for (const [key, value] of Object.entries(source ?? {})) {
        if (blocked.has(key)) continue;
        if (value && typeof value === 'object' && !Array.isArray(value)) {
            if (!target[key] || typeof target[key] !== 'object' || Array.isArray(target[key])) target[key] = {};
            mergeOptions(target[key], value);
        } else target[key] = value;
    }
    return target;
}
function theme(root) {
    const css = getComputedStyle(root), dark = !!root.closest('.dark');
    const read = (...names) => names.map(name => css.getPropertyValue(name).trim()).find(Boolean);
    return { dark, palette: palettes[dark ? 'dark' : 'light'], text: read('--fi-text', '--ui-text') || (dark ? '#efefef' : '#191919'),
        muted: read('--fi-text-muted', '--ui-muted') || (dark ? '#9c9c9c' : '#666666'),
        surface: read('--fi-surface', '--ui-surface') || (dark ? '#191919' : '#ffffff'),
        grid: read('--fi-divider', '--ui-divider') || (dark ? '#333333' : '#e4e4e7'), css };
}
const number = value => typeof value === 'number' && Number.isFinite(value);
function rangePoint(point, index) {
    const value = Array.isArray(point) ? point : [point?.x ?? index, point?.low ?? point?.start, point?.high ?? point?.end];
    if (value.length !== 3 || !number(value[1]) || !number(value[2]) || value[2] < value[1]) throw new Error('Ranges require [category, low/start, high/end] with increasing finite values.');
    return value;
}
function tree(nodes, depth = 0) {
    if (depth > 20 || !Array.isArray(nodes)) throw new Error('Invalid chart hierarchy.');
    return nodes.map(node => {
        if (!node || typeof node.name !== 'string' || (node.value != null && (!number(node.value) || node.value < 0))) throw new Error('Hierarchy nodes need a name and nonnegative value.');
        return { name: node.name, ...(node.value != null ? { value: node.value } : {}), ...(node.children ? { children: tree(node.children, depth + 1) } : {}) };
    });
}
// Network endpoints use unique node names. Sankey must be a DAG; Graph may contain cycles.
function network(nodes, links, acyclic) {
    if (!Array.isArray(links) || links.length > 10000) throw new Error('Network charts need at most 10,000 links.');
    const names = new Set();
    const data = nodes.map(node => {
        if (!node || typeof node.name !== 'string' || !node.name.trim() || names.has(node.name)) throw new Error('Network nodes need unique nonempty names.');
        if (node.value != null && (!number(node.value) || node.value < 0)) throw new Error('Node values must be nonnegative.');
        names.add(node.name);
        return { name: node.name, id: node.name, ...(node.value != null ? { value: node.value } : {}) };
    });
    const edges = links.map(link => {
        if (!link || !names.has(link.source) || !names.has(link.target)) throw new Error('Links must reference existing node names.');
        if ((acyclic || link.value != null) && (!number(link.value) || link.value < 0)) throw new Error('Link values must be finite and nonnegative.');
        return { source: link.source, target: link.target, ...(link.value != null ? { value: link.value } : {}) };
    });
    if (acyclic) {
        const degree = new Map(data.map(n => [n.name, 0])), next = new Map(data.map(n => [n.name, []]));
        for (const edge of edges) { degree.set(edge.target, degree.get(edge.target) + 1); next.get(edge.source).push(edge.target); }
        const queue = [...names].filter(name => degree.get(name) === 0);
        for (let i = 0; i < queue.length; i++) for (const target of next.get(queue[i])) {
            degree.set(target, degree.get(target) - 1); if (!degree.get(target)) queue.push(target);
        }
        if (queue.length !== data.length) throw new Error('Sankey links must not contain cycles.');
    }
    return { data, links: edges };
}
// Custom range marks support negative bounds without pretending low values are stacked totals.
function rangeRenderer(horizontal) {
    return (params, api) => {
        const category = api.value(0), low = api.value(1), high = api.value(2);
        const a = api.coord(horizontal ? [low, category] : [category, low]);
        const b = api.coord(horizontal ? [high, category] : [category, high]);
        const band = Math.min(24, Math.abs(api.size(horizontal ? [0, 1] : [1, 0])[horizontal ? 1 : 0]) * .6);
        const shape = echarts.graphic.clipRectByRect(horizontal
            ? { x: a[0], y: a[1] - band / 2, width: b[0] - a[0], height: band }
            : { x: a[0] - band / 2, y: b[1], width: band, height: a[1] - b[1] }, params.coordSys);
        return shape && { type: 'rect', shape, style: { fill: api.visual('color') } };
    };
}
function areaRenderer(points) {
    return (params, api) => {
        const index = params.dataIndex;
        if (index >= points.length - 1) return;
        const a = points[index], b = points[index + 1];
        return { type: 'polygon', shape: { points: [api.coord([a[0], a[1]]), api.coord([a[0], a[2]]), api.coord([b[0], b[2]]), api.coord([b[0], b[1]])] },
            style: { fill: api.visual('color'), opacity: .18 }, clipPath: { type: 'rect', shape: { x: params.coordSys.x, y: params.coordSys.y, width: params.coordSys.width, height: params.coordSys.height } } };
    };
}

export function chartOptions(config, root, identity = new Map()) {
    if (config.options?.scales || config.options?.plugins) throw new Error('Chart.js scales/plugins options must migrate to ECharts xAxis/yAxis/legend options.');
    const t = theme(root), labels = config.data?.labels ?? [], datasets = config.data?.datasets ?? [];
    const kind = config.type === 'doughnut' ? 'donut' : config.type;
    if (!Array.isArray(labels) || !Array.isArray(datasets) || datasets.length > 8) throw new Error('Charts support at most eight series. Use separate charts for more.');
    if (['scatter', 'bubble'].includes(kind) && datasets.length > 3) throw new Error('Scatter/bubble charts support at most three series; facet additional series.');
    const slot = name => {
        if (!identity.has(name)) identity.set(name, identity.size);
        if (identity.get(name) >= 8) throw new Error('At most eight distinct chart identities; use separate charts for more.');
        return identity.get(name);
    };
    const color = (name, explicit) => {
        const index = slot(name);
        return explicit && /^[a-z][a-z0-9-]*$/.test(explicit) ? t.css.getPropertyValue(`--${explicit}-${t.dark ? 400 : 600}`).trim() || t.palette[index] : t.palette[index];
    };
    const scalarKinds = ['area','line','bar','column','mixedLineAndColumn','pie','donut','polarArea','radar','radialbar','funnel'];
    for (const dataset of datasets) {
        if (typeof dataset.label !== 'string' || !Array.isArray(dataset.data) || dataset.data.length > 10000) throw new Error('Each series needs a label and at most 10,000 points.');
        if (scalarKinds.includes(kind) && dataset.data.some(value => value !== null && !number(value))) throw new Error('Expected finite numeric values or null gaps.');
    }
    const category = { type: 'category', data: labels, axisLabel: { color: t.muted }, axisLine: { show: false }, axisTick: { show: false }, splitLine: { show: false } };
    const value = { type: 'value', axisLabel: { color: t.muted }, axisLine: { show: false }, splitLine: { lineStyle: { color: t.grid } } };
    const option = { animation: false, backgroundColor: 'transparent', color: t.palette, textStyle: { color: t.text },
        aria: { enabled: true, decal: { show: matchMedia('(forced-colors: active)').matches } },
        tooltip: { trigger: ['line','area','rangeArea','mixedLineAndColumn'].includes(kind) ? 'axis' : 'item', renderMode: 'richText', confine: true, axisPointer: { type: 'line' } },
        legend: { show: datasets.length > 1, type: 'scroll', bottom: 0, textStyle: { color: t.text } },
        grid: { left: 12, right: 24, top: 24, bottom: datasets.length > 1 ? 48 : 20, containLabel: true },
        xAxis: { ...category }, yAxis: { ...value }, series: [] };
    const series = datasets.map((dataset, index) => {
        const c = color(dataset.label, dataset.fiColor ?? (index === 0 ? config.color : null)), id = slot(dataset.label);
        const extra = { ...dataset }; for (const key of ['label','data','fiColor']) delete extra[key];
        // A small compatibility bridge for basic styling. Complex Chart.js options must migrate explicitly.
        if (extra.tension != null) { extra.smooth ??= extra.tension; delete extra.tension; }
        if (extra.fill === true) extra.areaStyle ??= { opacity: .1 };
        delete extra.fill;
        if (extra.borderColor) extra.lineStyle = { ...extra.lineStyle, color: extra.borderColor };
        if (extra.backgroundColor) extra.itemStyle = { ...extra.itemStyle, color: extra.backgroundColor };
        delete extra.borderColor; delete extra.backgroundColor;
        const common = { id: dataset.label, name: dataset.label, data: dataset.data, itemStyle: { color: c, borderColor: t.surface, borderWidth: 2 },
            lineStyle: { width: 2, type: ['solid','dashed','dotted'][id % 3] }, symbol: symbols[id], symbolSize: 8 };
        let result;
        if (['line','area','bar','column','mixedLineAndColumn'].includes(kind)) {
            const type = kind === 'mixedLineAndColumn' ? (extra.type ?? (index === 0 ? 'bar' : 'line')) : ['bar','column'].includes(kind) ? 'bar' : 'line';
            result = { ...common, type, barMaxWidth: 24, ...(type === 'bar' ? { itemStyle: { ...common.itemStyle, borderRadius: kind === 'bar' ? [0,4,4,0] : [4,4,0,0] } } : {}),
                ...(kind === 'area' ? { areaStyle: { opacity: .1 } } : {}),
                ...(type === 'line' && datasets.length > 1 && datasets.length <= 4 ? { endLabel: { show: true, formatter: '{a}', color: t.text }, labelLayout: { moveOverlap: 'shiftY' } } : {}) };
        } else if (kind === 'scatter' || kind === 'bubble') {
            const points = dataset.data.map(point => { const p = Array.isArray(point) ? point : [point?.x, point?.y, ...(kind === 'bubble' ? [point?.r] : [])];
                if (!number(p[0]) || !number(p[1]) || (kind === 'bubble' && (!number(p[2]) || p[2] < 0))) throw new Error('Scatter needs [x,y]; bubble needs [x,y,r] with nonnegative radius.'); return p; });
            result = { ...common, type: 'scatter', data: points, symbolSize: kind === 'bubble' ? point => Math.max(8, Math.min(100, point[2] * 2)) : 10 };
        } else if (kind === 'boxplot' || kind === 'candlestick') {
            const length = kind === 'boxplot' ? 5 : 4;
            if (dataset.data.some(point => !Array.isArray(point) || point.length !== length || point.some(v => !number(v)))) throw new Error(`${kind} requires ${length} finite values per point.`);
            if (dataset.data.some(p => kind === 'boxplot' ? p.some((v, i) => i > 0 && v < p[i - 1]) : p[2] > Math.min(p[0], p[1]) || p[3] < Math.max(p[0], p[1]))) throw new Error('Invalid low/high ordering.');
            result = { ...common, type: kind, ...(kind === 'candlestick' ? { itemStyle: { color: c, color0: t.surface, borderColor: c, borderColor0: c } } : {}) };
        } else if (['pie','donut','polarArea','funnel'].includes(kind)) {
            if (dataset.data.some(v => v != null && v < 0)) throw new Error('Part-to-whole charts require nonnegative values.');
            const items = dataset.data.map((v, i) => ({ name: labels[i] ?? String(i + 1), value: v, itemStyle: { color: kind === 'funnel' ? c : color(labels[i] ?? String(i + 1)) } }));
            result = { ...common, type: kind === 'funnel' ? 'funnel' : 'pie', data: items,
                radius: kind === 'donut' ? ['45%','70%'] : '70%', ...(kind === 'polarArea' ? { roseType: 'area' } : {}),
                label: { color: t.text }, ...(kind === 'funnel' ? { sort: 'none', left: '15%', width: '70%', top: 16, bottom: 45 } : {}) };
        } else if (kind === 'radar') result = { ...common, type: 'radar', data: [{ name: dataset.label, value: dataset.data }], areaStyle: { opacity: .1 } };
        else if (kind === 'radialbar') {
            if (dataset.data.some(v => v == null || v < 0 || v > 100)) throw new Error('Radialbar values must be percentages from 0 to 100.');
            result = { ...common, type: 'bar', coordinateSystem: 'polar', roundCap: true, barMaxWidth: 20 };
        } else if (kind === 'gauge') {
            const min = extra.min ?? 0, max = extra.max ?? 100;
            if (!number(min) || !number(max) || max <= min || dataset.data.length !== 1 || !number(dataset.data[0]) || dataset.data[0] < min || dataset.data[0] > max)
                throw new Error('Each gauge needs one finite value inside its min/max bounds (default 0–100).');
            result = { ...common, type: 'gauge', min, max, data: [{ name: dataset.label, value: dataset.data[0] }],
                center: [`${(index + .5) * 100 / datasets.length}%`, '55%'], radius: `${Math.min(80, 85 / datasets.length)}%`,
                progress: { show: true, width: 10 }, axisLine: { lineStyle: { width: 10, color: [[1, t.grid]] } },
                axisTick: { show: false }, splitLine: { length: 8, lineStyle: { color: t.muted } }, axisLabel: { color: t.muted, distance: 15 },
                pointer: { itemStyle: { color: c } }, title: { color: t.text, offsetCenter: [0, '75%'] }, detail: { color: t.text, fontSize: 24, offsetCenter: [0, '40%'], valueAnimation: false } };
        } else if (kind === 'sankey' || kind === 'graph') {
            const validated = network(dataset.data, extra.links ?? [], kind === 'sankey');
            delete extra.links;
            result = { ...common, ...validated, type: kind, label: { show: true, color: t.text },
                ...(kind === 'sankey' ? { left: '8%', right: '18%', top: 24, bottom: 36, nodeWidth: 18, nodeGap: 20,
                    lineStyle: { color: c, opacity: .25, curveness: .5 }, emphasis: { focus: 'adjacency' } }
                : { layout: 'circular', roam: true, symbolSize: 32, edgeSymbol: ['none','arrow'], edgeSymbolSize: 8,
                    lineStyle: { color: t.muted, width: 2, curveness: .15 }, label: { show: true, position: 'right', color: t.text },
                    force: { repulsion: 180, edgeLength: 100 }, emphasis: { focus: 'adjacency' } }) };
        } else if (kind === 'tree') {
            if (dataset.data.length !== 1) throw new Error('Tree needs exactly one root node.');
            result = { ...common, type: 'tree', data: tree(dataset.data), left: '12%', right: '22%', top: 24, bottom: 36,
                initialTreeDepth: -1, expandAndCollapse: true, symbolSize: 10, lineStyle: { color: t.muted, width: 2 },
                label: { position: 'left', align: 'right', color: t.text }, leaves: { label: { position: 'right', align: 'left', color: t.text } } };
        } else if (kind === 'heatmap') {
            if (dataset.data.some(p => !Array.isArray(p) || p.length !== 3 || p.some(v => !number(v)))) throw new Error('Heatmap needs [xIndex,yIndex,value].');
            const ys = config.options?.yAxis?.data ?? labels;
            if (!Array.isArray(ys) || dataset.data.some(p => !Number.isInteger(p[0]) || !Number.isInteger(p[1]) || p[0] < 0 || p[0] >= labels.length || p[1] < 0 || p[1] >= ys.length)) throw new Error('Heatmap indices must reference X/Y categories.');
            result = { ...common, type: 'heatmap', itemStyle: { borderColor: t.surface, borderWidth: 2 }, label: { show: true, color: t.text } };
        } else if (kind === 'treemap' || kind === 'sunburst') result = { ...common, type: kind, data: tree(dataset.data), label: { color: t.text }, ...(kind === 'treemap' ? { roam: false, breadcrumb: { show: false } } : { radius: ['10%','85%'] }) };
        else if (kind === 'timelineRangeBars' || kind === 'rangeArea') {
            const points = dataset.data.map(rangePoint);
            if (kind === 'rangeArea' && points.some((p, i) => i && p[0] <= points[i - 1][0])) throw new Error('RangeArea category indices must increase.');
            result = { ...common, type: 'custom', data: points, renderItem: kind === 'timelineRangeBars' ? rangeRenderer(true) : areaRenderer(points),
                encode: kind === 'timelineRangeBars' ? { x: [1,2], y: 0, tooltip: [1,2] } : { x: 0, y: [1,2], tooltip: [1,2] } };
        } else throw new Error(`Unsupported chart type: ${kind}`);
        return mergeOptions(result, extra);
    });
    option.series = series;
    if (kind === 'bar' || kind === 'timelineRangeBars') { option.xAxis = { ...value }; option.yAxis = { ...category, inverse: true }; }
    if (kind === 'scatter' || kind === 'bubble') option.xAxis = { ...value };
    if (kind === 'heatmap') {
        option.yAxis = { ...category, data: config.options?.yAxis?.data ?? labels };
        const values = datasets.flatMap(d => d.data.map(p => p[2]));
        option.visualMap = { min: Math.min(0,...values), max: Math.max(1,...values), calculable: true, orient: 'horizontal', bottom: 0,
            inRange: { color: t.dark ? ['#1757ac','#84b9f3'] : ['#cce3fd','#1757ac'] }, textStyle: { color: t.text } };
        option.grid.bottom = 60;
    }
    if (['pie','donut','polarArea','radar','radialbar','treemap','sunburst','funnel','gauge','sankey','tree','graph'].includes(kind)) { delete option.xAxis; delete option.yAxis; delete option.grid; }
    if (['pie','donut','polarArea'].includes(kind)) option.legend.show = labels.length > 1;
    if (kind === 'radar') option.radar = { indicator: labels.map((name, i) => ({ name, max: Math.max(1,...datasets.map(d => d.data[i] ?? 0)) * 1.2 })), axisName: { color: t.text }, splitLine: { lineStyle: { color: t.grid } }, splitArea: { show: false } };
    if (kind === 'radialbar') { option.polar = { radius: ['15%','80%'] }; option.angleAxis = { ...value, min: 0, max: 100, startAngle: 90 }; option.radiusAxis = { ...category }; }
    mergeOptions(option, config.options);
    // Keep tooltips text-only even if user data includes markup.
    option.tooltip = { ...option.tooltip, renderMode: 'richText' };
    return option;
}

export function mountChart(host) {
    // ECharts keeps pixel-sized children until ResizeObserver runs; contain them during a shrink.
    const overflow = host.style.overflow;
    host.style.overflow = 'hidden';
    const instance = echarts.init(host, null, { renderer: 'canvas' });
    const observer = new ResizeObserver(() => { if (host.isConnected && !instance.isDisposed()) instance.resize(); });
    observer.observe(host);
    return { instance, cleanup() { observer.disconnect(); instance.dispose(); host.style.overflow = overflow; } };
}
window.DotBlazeCharts = { get: root => echarts.getInstanceByDom(typeof root === 'string' ? document.querySelector(root) : root) };
