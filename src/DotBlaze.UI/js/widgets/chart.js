import { chartOptions, mountChart } from "../charts.js";
import { states, all, destroy } from "./shared.js";

function tableData(root) {
  const names = all(root, 'thead th').slice(1).map(el => el.textContent.trim());
  const rows = all(root, 'tbody tr').map(row => ({ label: row.cells[0]?.textContent.trim(), values: [...row.cells].slice(1).map(cell => cell.textContent.trim() === '' ? NaN : Number(cell.textContent.trim())) }));
  if (!names.length || names.length > 4 || new Set(names).size !== names.length || !rows.length || rows.some(row => !row.label || row.values.length !== names.length || row.values.some(v => !Number.isFinite(v)))) throw new Error('Chart needs 1–4 uniquely named numeric series, a header row and finite values in every row.');
  return { names, rows };
}
export function chart(root) {
  const host = root.querySelector('[data-chart-host]'), type = root.dataset.chartType || 'bar', stacked = root.hasAttribute('data-stacked');
  let data;
  try { data = tableData(root); } catch (e) { root.querySelector('[data-ui-chart-error]').textContent = e.message; root.querySelector('details').open = true; destroy(root); return; }
  let state = states.get(root);
  if (state && state.host !== host) { destroy(root); state = null; }
  const identity = state?.identity ?? new Map();
  const config = { type: type === 'bar' ? 'column' : type, data: { labels: data.rows.map(row => row.label), datasets: data.names.map((label, i) => ({ label, data: data.rows.map(row => row.values[i]), ...(stacked ? { stack: 'total' } : {}) })) } };
  const signature = JSON.stringify([config, !!root.closest('.dark')]);
  if (state?.signature === signature) return;
  try {
    const options = chartOptions(config, root, identity);
    if (!state) { state = { kind: 'chart', host, identity, ...mountChart(host) }; states.set(root, state); }
    state.instance.setOption(options, { notMerge: true }); state.signature = signature;
    root.querySelector('[data-ui-chart-error]').textContent = '';
  } catch (error) { root.querySelector('[data-ui-chart-error]').textContent = error.message; root.querySelector('details').open = true; destroy(root); }
}
