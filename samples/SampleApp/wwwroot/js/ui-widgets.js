(() => {
  if (window.DotBlazeWidgets) return;
  const states = new Map();
  const selector = '[data-ui-rich-editor],[data-ui-picker],[data-ui-chart],[data-ui-kanban]';
  const all = (el, sel) => [...el.querySelectorAll(sel)];
  const emit = el => { el.dispatchEvent(new Event('input', { bubbles: true })); el.dispatchEvent(new Event('change', { bubbles: true })); };
  const blocked = el => el.disabled || el.readOnly;
  const clean = html => DOMPurify.sanitize(html, { ALLOWED_TAGS: ['p','br','strong','em','s','del','a','ul','ol','li','h1','h2','h3','blockquote','pre','code','span'], ALLOWED_ATTR: ['href','target','rel','class','data-list'], ALLOW_DATA_ATTR: false });
  // HTML is an internal rendering format only; form values and Live state stay Markdown.
  const markdownHtml = value => clean(marked.parse(value, { async: false, gfm: true })).replace(/<del>/g, '<s>').replace(/<\/del>/g, '</s>');
  function editorMarkdown(quill) {
    const converter = new TurndownService({ headingStyle: 'atx', codeBlockStyle: 'fenced', bulletListMarker: '-', emDelimiter: '*' });
    converter.addRule('strike', { filter: ['del', 's', 'strike'], replacement: content => content ? `~~${content}~~` : '' });
    const document = new DOMParser().parseFromString(quill.getSemanticHTML(), 'text/html');
    // Turndown recognizes pre > code, while Quill exports plain pre elements.
    document.querySelectorAll('pre').forEach(pre => {
      if (pre.querySelector('code')) return;
      const code = document.createElement('code');
      code.textContent = pre.textContent.replace(/^\n/, '').replace(/\n$/, '');
      pre.replaceChildren(code);
    });
    return converter.turndown(clean(document.body.innerHTML));
  }
  function editor(root) {
    if (!window.Quill || !window.DOMPurify || !window.marked || !window.TurndownService)
      throw new Error('Editor requires quill.js, purify.js, marked.js and turndown.js');
    const source = root.querySelector('textarea'), host = root.querySelector('[data-ui-editor-host]');
    let state = states.get(root);
    if (state && state.source !== source) { destroy(root); state = null; }
    if (!state) {
      host.replaceChildren();
      const area = document.createElement('div'); host.append(area);
      const quill = new Quill(area, {
        theme: 'snow', readOnly: blocked(source),
        formats: ['header','bold','italic','strike','blockquote','list','link','code-block'],
        modules: { toolbar: [[{ header: [1, 2, 3, false] }], ['bold','italic','strike'], [{ list: 'ordered' }, { list: 'bullet' }], ['blockquote','code-block','link'], ['clean']] },
      });
      const html = markdownHtml(source.value);
      quill.clipboard.dangerouslyPasteHTML(html, 'silent');
      quill.root.setAttribute('role', 'textbox'); quill.root.setAttribute('aria-multiline', 'true');
      quill.root.setAttribute('aria-label', source.labels?.[0]?.textContent || source.getAttribute('aria-label') || 'Rich text content');
      quill.root.id = source.id ? source.id + '-editor' : '';
      if (source.hasAttribute('aria-describedby')) quill.root.setAttribute('aria-describedby', source.getAttribute('aria-describedby'));
      all(host, '.ql-toolbar button').forEach(button => {
        const format = [...button.classList].find(c => c.startsWith('ql-'))?.slice(3) || 'Format';
        button.type = 'button'; button.setAttribute('aria-label', `${format}${button.value ? ' ' + button.value : ''}`);
      });
      source.classList.add('ui-widget-source'); source.tabIndex = -1;
      state = { kind: 'editor', source, host, quill, value: source.value, syncing: false };
      states.set(root, state);
      const change = () => {
        if (state.syncing || blocked(source)) return;
        source.value = quill.getLength() <= 1 ? '' : editorMarkdown(quill);
        state.value = source.value; emit(source);
      };
      quill.on('text-change', change);
      const invalid = () => quill.focus(); source.addEventListener('invalid', invalid);
      state.cleanup = () => { quill.off('text-change', change); source.removeEventListener('invalid', invalid); source.classList.remove('ui-widget-source'); source.removeAttribute('tabindex'); quill.disable(); host.replaceChildren(); };
    }
    state.quill.enable(!blocked(source));
    state.quill.root.setAttribute('aria-readonly', String(blocked(source)));
    state.quill.root.setAttribute('aria-invalid', source.getAttribute('aria-invalid') || 'false');
    all(host, '.ql-toolbar button, .ql-toolbar select').forEach(el => { el.disabled = blocked(source); });
    if (source.value !== state.value) {
      state.syncing = true;
      const range = state.quill.getSelection();
      state.quill.clipboard.dangerouslyPasteHTML(markdownHtml(source.value), 'silent');
      if (range) state.quill.setSelection(Math.min(range.index, state.quill.getLength() - 1), 0, 'silent');
      state.syncing = false; state.value = source.value;
    }
  }
  const formats = { date: 'Y-m-d', datetime: 'Y-m-d\\TH:i', time: 'H:i' };
  function picker(root) {
    if (!window.flatpickr) throw new Error('Date/time picker requires flatpickr.js');
    const input = root.querySelector('input'), host = root.querySelector('[data-ui-picker-host]'), kind = root.dataset.uiPicker;
    const signature = JSON.stringify([input.min, input.max, input.disabled, input.readOnly, root.dataset.inline, root.dataset.minuteStep]);
    let state = states.get(root);
    if (state && (state.input !== input || state.signature !== signature)) { destroy(root); state = null; }
    if (!state) {
      const originalReadonly = input.readOnly;
      const fp = flatpickr(input, {
        disableMobile: true, allowInput: true, dateFormat: formats[kind] || formats.date,
        enableTime: kind !== 'date', noCalendar: kind === 'time', time_24hr: true,
        minuteIncrement: Math.max(1, Math.min(60, Number(root.dataset.minuteStep) || 1)),
        inline: root.hasAttribute('data-inline'), appendTo: host,
        position: instance => {
          if (instance.config.inline) return;
          // Flatpickr's default uses document coordinates, but our host is inside a positioned root.
          const calendar = instance.calendarContainer, field = input.getBoundingClientRect(), parent = root.getBoundingClientRect();
          const above = window.innerHeight - field.bottom < calendar.offsetHeight + 2 && field.top >= calendar.offsetHeight + 2;
          const left = Math.max(0, Math.min(field.left, document.documentElement.clientWidth - calendar.offsetWidth));
          calendar.classList.toggle('arrowTop', !above);
          calendar.classList.toggle('arrowBottom', above);
          calendar.style.top = `${(above ? field.top - calendar.offsetHeight - 2 : field.bottom + 2) - parent.top - root.clientTop + root.scrollTop}px`;
          calendar.style.left = `${left - parent.left - root.clientLeft + root.scrollLeft}px`;
          calendar.style.right = 'auto';
        },
        minDate: kind !== 'time' ? input.min || undefined : undefined,
        maxDate: kind !== 'time' ? input.max || undefined : undefined,
        minTime: kind === 'time' ? input.min || undefined : undefined,
        maxTime: kind === 'time' ? input.max || undefined : undefined,
        clickOpens: !blocked(input),
        onChange: () => { if (states.has(root)) states.get(root).value = input.value; },
        onOpen: (_, __, instance) => { if (input.disabled || originalReadonly) instance.close(); },
      });
      input.readOnly = originalReadonly;
      const container = fp.calendarContainer;
      container.setAttribute('aria-label', input.labels?.[0]?.textContent || input.getAttribute('aria-label') || 'Choose date and time');
      if (!root.hasAttribute('data-inline')) container.setAttribute('role', 'dialog');
      all(container, '.flatpickr-prev-month,.flatpickr-next-month').forEach((el, i) => {
        el.tabIndex = 0; el.setAttribute('role', 'button'); el.setAttribute('aria-label', i ? 'Next month' : 'Previous month');
        el.addEventListener('keydown', event => { if (['Enter',' '].includes(event.key)) { event.preventDefault(); el.click(); } });
      });
      const close = event => { if (event.key === 'Escape') { fp.close(); input.focus(); } };
      container.addEventListener('keydown', close);
      state = { kind: 'picker', input, fp, signature, value: input.value, cleanup: () => { container.removeEventListener('keydown', close); fp.destroy(); input.readOnly = originalReadonly; } };
      states.set(root, state);
    }
    if (input.value !== state.value) { state.fp.setDate(input.value, false); state.value = input.value; }
    root.classList.toggle('ui-widget-disabled', blocked(input));
    if (root.hasAttribute('data-inline')) state.fp.calendarContainer.inert = blocked(input);
  }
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
  function chart(root) {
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
  function board(root) {
    if (!window.Sortable) throw new Error('Kanban requires sortable.js');
    const columns = all(root, '[data-ui-column]').filter(el => el.closest('[data-ui-kanban]') === root);
    let state = states.get(root);
    if (state && (state.columns.length !== columns.length || state.columns.some((el, i) => el !== columns[i]))) { destroy(root); state = null; }
    if (!state) {
      const sortables = columns.map(column => new Sortable(column, {
        group: { name: 'ui-board-' + crypto.randomUUID(), pull: true, put: (_to, from) => root.contains(from.el) },
        draggable: '[data-ui-card]', handle: '[data-ui-drag-handle]', animation: 150,
        onEnd: event => { window.DotBlazeUI?.syncBoard(root, true); const status = root.querySelector('[data-ui-kanban-status]'); if (status) status.textContent = `Moved ${event.item.dataset.uiCard} to ${event.to.getAttribute('aria-label') || event.to.dataset.uiColumn}`; },
      }));
      state = { kind: 'board', columns, sortables, cleanup: () => sortables.forEach(s => s.destroy()) }; states.set(root, state);
    }
    for (const card of all(root, '[data-ui-card]')) if (!card.querySelector('[data-ui-drag-handle]')) {
      const handle = document.createElement('span'); handle.dataset.uiDragHandle = ''; handle.className = 'ui-drag-handle'; handle.textContent = '⠿'; handle.setAttribute('aria-hidden', 'true'); handle.title = 'Drag to move; keyboard controls are below'; card.prepend(handle);
    }
  }
  function destroy(root) { const state = states.get(root); if (!state) return; states.delete(root); state.cleanup(); }
  function init(scope = document) {
    for (const root of states.keys()) if (!root.isConnected) destroy(root);
    const roots = scope.matches?.(selector) ? [scope, ...all(scope, selector)] : all(scope, selector);
    for (const root of roots) {
      if (root.hasAttribute('data-ui-rich-editor')) editor(root);
      else if (root.hasAttribute('data-ui-picker')) picker(root);
      else if (root.hasAttribute('data-ui-chart')) chart(root);
      else board(root);
    }
  }
  window.DotBlazeWidgets = { init, get: root => states.get(typeof root === 'string' ? document.querySelector(root) : root), destroy };
  function hook() {
    window.Live?.hook('morph.updated', ({ el }) => init(el));
    window.Live?.hook('component.destroy', ({ component }) => { for (const root of states.keys()) if (root === component.el || component.el.contains(root)) destroy(root); });
  }
  if (window.Live) hook(); else document.addEventListener('live:init', hook, { once: true });
  document.addEventListener('live:navigating', () => { for (const root of [...states.keys()]) destroy(root); });
  document.addEventListener('live:navigated', () => init());
  document.addEventListener('reset', event => setTimeout(() => init(event.target), 0));
  // Widgets create DOM internally; only initialize newly introduced component roots, not every widget child.
  new MutationObserver(records => {
    for (const root of states.keys()) if (!root.isConnected) destroy(root);
    for (const record of records) for (const node of record.addedNodes)
      if (node.nodeType === 1 && (node.matches(selector) || node.querySelector(selector))) init(node);
    if (records.some(r => r.type === 'attributes' && r.attributeName === 'class'))
      for (const root of states.keys()) if (root.hasAttribute('data-ui-chart')) chart(root);
  }).observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: ['class'] });
  document.addEventListener('click', event => {
    const label = event.target.closest('label[for]'); if (!label) return;
    const source = document.getElementById(label.htmlFor), root = source?.closest('[data-ui-rich-editor]');
    if (root && states.has(root)) { event.preventDefault(); states.get(root).quill.focus(); }
  });
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', () => init(), { once: true }); else init();
})();
