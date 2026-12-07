import { states, all, destroy } from "./shared.js";

function tableData(root) {
  const names = all(root, 'thead th').slice(1).map(el => el.textContent.trim());
  const rows = all(root, 'tbody tr').map(row => ({ label: row.cells[0]?.textContent.trim(), values: [...row.cells].slice(1).map(cell => cell.textContent.trim() === '' ? NaN : Number(cell.textContent.trim())) }));
  if (!names.length || names.length > 4 || new Set(names).size !== names.length || !rows.length || rows.some(row => !row.label || row.values.length !== names.length || row.values.some(v => !Number.isFinite(v)))) throw new Error('Chart needs 1–4 uniquely named numeric series, a header row and finite values in every row.');
  return { names, rows };
}
// Theme palette from --ui-chart-1…4 (amber, blue, emerald, rose by default), retained by series name across updates;
// dash/point shape also encode each series. The fallbacks apply when ui.css is not loaded.
const palettes = { light: ['#f59e0b','#2563eb','#059669','#e11d48'], dark: ['#fbbf24','#60a5fa','#34d399','#fb7185'] };
const seriesColor = (css, dark, slot) => css.getPropertyValue(`--ui-chart-${slot + 1}`).trim() || palettes[dark ? 'dark' : 'light'][slot];
export function chart(root) {
  if (!window.Chart) throw new Error('Chart requires chart.js');
  const canvas = root.querySelector('canvas'), type = root.dataset.chartType || 'bar', stacked = root.hasAttribute('data-stacked');
  let data;
  try { data = tableData(root); } catch (e) { root.querySelector('[data-ui-chart-error]').textContent = e.message; root.querySelector('details').open = true; if (states.has(root)) destroy(root); return; }
  root.querySelector('[data-ui-chart-error]').textContent = '';
  let state = states.get(root);
  if (state && state.canvas !== canvas) { destroy(root); state = null; }
  const dark = !!root.closest('.dark'), css = getComputedStyle(root), ink = css.getPropertyValue('--ui-text').trim(), muted = css.getPropertyValue('--ui-muted').trim() || ink, border = css.getPropertyValue('--ui-divider').trim() || css.getPropertyValue('--ui-border').trim();
  const signature = JSON.stringify([data, type, stacked, dark]);
  if (state?.signature === signature) return;
  const identity = state?.identity || new Map();
  for (const name of data.names) if (!identity.has(name)) identity.set(name, identity.size);
  if (identity.size > 4) { root.querySelector('[data-ui-chart-error]').textContent = 'At most four distinct series names per chart instance; use separate charts for more.'; root.querySelector('details').open = true; return; }
  const datasets = data.names.map((name, i) => {
    const slot = identity.get(name), color = seriesColor(css, dark, slot);
    return { label: name, data: data.rows.map(row => row.values[i]), borderColor: type === 'bar' ? css.getPropertyValue('--ui-surface').trim() : color, backgroundColor: color,
      borderWidth: 2, borderRadius: type === 'bar' ? 4 : 0, borderSkipped: 'start',
      pointRadius: 4, pointHoverRadius: 6, pointBackgroundColor: color, pointBorderColor: css.getPropertyValue('--ui-surface').trim(), pointBorderWidth: 2, pointStyle: ['circle','rect','triangle','rectRot'][slot],
      borderDash: type === 'line' ? [[], [6,3], [2,2], [8,3,2,3]][slot] : [],
      fill: false, tension: 0,
    };
  });
  const labelPlugin = { id: 'uiSeriesLabels', afterDatasetsDraw(chart) {
    if (chart.config.type !== 'line' || chart.data.datasets.length < 2) return;
    const ctx = chart.ctx; ctx.save(); ctx.fillStyle = getComputedStyle(root).getPropertyValue('--ui-text').trim() || ink; ctx.font = '12px sans-serif';
    let previous = -Infinity;
    const ends = chart.data.datasets.map((set, i) => ({ name: set.label, point: chart.getDatasetMeta(i).data.at(-1) })).filter(x => x.point).sort((a,b) => a.point.y-b.point.y);
    for (const end of ends) { const y = Math.max(end.point.y, previous + 15); ctx.fillText(end.name, end.point.x + 8, y); previous = y; }
    ctx.restore();
  } };
  const config = { plugins: [labelPlugin], type, data: { labels: data.rows.map(row => row.label), datasets }, options: {
    responsive: true, maintainAspectRatio: false, animation: false, layout: { padding: { right: type === 'line' && data.names.length > 1 ? 95 : 0 } },
    interaction: { mode: 'index', intersect: false },
    plugins: { legend: { display: data.names.length > 1, labels: { color: ink, usePointStyle: true } }, tooltip: { enabled: true } },
    scales: { x: { stacked, ticks: { color: muted }, grid: { display: false } }, y: { stacked, beginAtZero: true, ticks: { color: muted }, grid: { color: border } } },
  } };
  if (!state) {
    const instance = new Chart(canvas, config);
    state = { kind: 'chart', canvas, instance, identity, signature, cleanup: () => instance.destroy() }; states.set(root, state);
  } else {
    state.instance.config.type = type; state.instance.data = config.data; state.instance.options = config.options; state.instance.update('none'); state.signature = signature;
  }
}
