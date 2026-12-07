// DotBlaze.Panel form fields: scripted fields keep their string state in a hidden [data-fi-state] input that carries the
// live:model binding; this script syncs their UI with it. Fields are found by [data-fi-field] and set up once; after
// every morph, sync() re-renders a field's UI when its state changed on the server.
(() => {
    if (window.DotBlazeForms) return;
    const script = document.currentScript?.getAttribute('src') || document.querySelector('script[src*="/assets/panel.js"]')?.getAttribute('src') || '';
    const base = script.replace(/panel\.js.*$/, '');
    const loaded = {};
    const load = file => loaded[file] ??= new Promise((resolve, reject) => {
        const el = file.endsWith('.css') ? Object.assign(document.createElement('link'), { rel: 'stylesheet', href: base + file }) : Object.assign(document.createElement('script'), { src: base + file });
        el.onload = resolve; el.onerror = () => reject(new Error('Could not load ' + file));
        document.head.append(el);
    });
    const $ = (root, selector) => root.querySelector(selector);
    const all = (root, selector) => [...root.querySelectorAll(selector)];
    const own = (root, selector) => all(root, selector).filter(el => el.closest('[data-fi-field]') === root);
    const parse = (text, fallback) => { try { const value = JSON.parse(text); return value ?? fallback; } catch { return fallback; } };
    const el = (tag, className, attributes = {}) => {
        const node = document.createElement(tag);
        if (className) node.className = className;
        for (const [name, value] of Object.entries(attributes)) if (value !== null && value !== undefined && value !== false) node.setAttribute(name, value === true ? '' : value);
        return node;
    };
    const icon = path => `<svg class="fi-icon-sm" viewBox="0 0 20 20" fill="currentColor" aria-hidden="true"><path d="${path}"/></svg>`;
    const icons = {
        x: 'M6.28 5.22a.75.75 0 0 0-1.06 1.06L8.94 10l-3.72 3.72a.75.75 0 1 0 1.06 1.06L10 11.06l3.72 3.72a.75.75 0 1 0 1.06-1.06L11.06 10l3.72-3.72a.75.75 0 0 0-1.06-1.06L10 8.94 6.28 5.22Z',
        up: 'M10 17a.75.75 0 0 1-.75-.75V5.612L5.29 9.77a.75.75 0 0 1-1.08-1.04l5.25-5.5a.75.75 0 0 1 1.08 0l5.25 5.5a.75.75 0 1 1-1.08 1.04l-3.96-4.158V16.25A.75.75 0 0 1 10 17Z',
        down: 'M10 3a.75.75 0 0 1 .75.75v10.638l3.96-4.158a.75.75 0 1 1 1.08 1.04l-5.25 5.5a.75.75 0 0 1-1.08 0l-5.25-5.5a.75.75 0 1 1 1.08-1.04l3.96 4.158V3.75A.75.75 0 0 1 10 3Z',
        trash: 'M8.75 1A2.75 2.75 0 0 0 6 3.75v.443c-.795.077-1.584.176-2.365.298a.75.75 0 1 0 .23 1.482l.149-.022.841 10.518A2.75 2.75 0 0 0 7.596 19h4.807a2.75 2.75 0 0 0 2.742-2.53l.841-10.52.149.023a.75.75 0 0 0 .23-1.482A41.03 41.03 0 0 0 14 4.193V3.75A2.75 2.75 0 0 0 11.25 1h-2.5ZM10 4c.84 0 1.673.025 2.5.075V3.75c0-.69-.56-1.25-1.25-1.25h-2.5c-.69 0-1.25.56-1.25 1.25v.325C8.327 4.025 9.16 4 10 4Z',
    };

    /** Writes a value into a field's state input and tells Live about it (input, change; focusout for .blur bindings). */
    function emit(state, value) {
        if (!state || state.value === value) return;
        state.value = value;
        state.dispatchEvent(new Event('input', { bubbles: true }));
        state.dispatchEvent(new Event('change', { bubbles: true }));
        if ([...state.attributes].some(a => a.name.startsWith('live:model.blur'))) state.dispatchEvent(new FocusEvent('focusout', { bubbles: true }));
    }
    const stateOf = root => own(root, '[data-fi-state]')[0];

    const widgets = {
        // ---- tags input ----
        tags(root) {
            const state = stateOf(root), list = $(root, '.fi-fo-tags-input-tags'), input = $(root, '[data-fi-tag-input]');
            const separator = root.dataset.separator || null, keys = parse(root.dataset.splitKeys, ['Enter']);
            const read = () => separator && !state.value.trim().startsWith('[') ? state.value.split(separator).map(t => t.trim()).filter(Boolean) : parse(state.value || '[]', []);
            const write = tags => emit(state, separator ? tags.join(separator) : JSON.stringify(tags));
            let rendered = null;
            const render = () => {
                rendered = state.value;
                const tags = read();
                list.replaceChildren(...tags.map((tag, index) => {
                    const pill = el('span', 'fi-badge fi-color-' + (root.dataset.color || 'primary'), { role: 'listitem', 'data-tag': tag });
                    pill.append(el('span'));
                    pill.firstChild.textContent = (root.dataset.prefix || '') + tag + (root.dataset.suffix || '');
                    if (!root.dataset.readonly) {
                        if (root.dataset.reorderable && index > 0) {
                            const left = el('button', 'fi-badge-delete-btn', { type: 'button', 'aria-label': 'Move ' + tag + ' left' });
                            left.innerHTML = icon(icons.up); left.style.transform = 'rotate(-90deg)';
                            left.addEventListener('click', () => { const next = read(); next.splice(index - 1, 0, next.splice(index, 1)[0]); write(next); render(); });
                            pill.append(left);
                        }
                        const remove = el('button', 'fi-badge-delete-btn', { type: 'button', 'data-fi-tag-remove': true, 'aria-label': 'Remove ' + tag });
                        remove.innerHTML = icon(icons.x);
                        remove.addEventListener('click', () => { write(read().filter((_, i) => i !== index)); render(); input?.focus(); });
                        pill.append(remove);
                    }
                    return pill;
                }));
            };
            const add = () => {
                const values = input.value.split(separator || '\u0000').map(v => v.trim()).filter(Boolean);
                input.value = '';
                if (!values.length) return;
                const tags = read();
                for (const value of values) if (!tags.some(t => t.toLowerCase() === value.toLowerCase())) tags.push(value);
                write(tags); render();
            };
            input?.addEventListener('keydown', event => {
                if (keys.includes(event.key) && input.value.trim()) { event.preventDefault(); add(); }
                else if (event.key === 'Backspace' && !input.value) { const tags = read(); if (tags.length) { tags.pop(); write(tags); render(); } }
            });
            input?.addEventListener('change', add);   // picking a datalist suggestion
            input?.addEventListener('blur', add);
            render();
            return { sync() { if (state.value !== rendered) render(); } };
        },

        // ---- key-value ----
        'key-value'(root) {
            const state = stateOf(root), body = $(root, 'tbody'), d = root.dataset;
            const rows = () => all(body, 'tr').map(tr => [$(tr, '[data-fi-kv=key]').value, $(tr, '[data-fi-kv=value]').value]);
            const write = () => {
                const object = {};
                for (const [key, value] of rows()) if (key.trim() !== '' && !(key in object)) object[key] = value;
                emit(state, JSON.stringify(object));
            };
            const row = (key, value) => {
                const tr = el('tr');
                const cell = (kind, text, label, placeholder, editable) => {
                    const td = el('td'), input = el('input', 'fi-input', { type: 'text', 'data-fi-kv': kind, 'aria-label': label, placeholder, readonly: !editable });
                    input.value = text; td.append(input); return td;
                };
                tr.append(cell('key', key, d.keyLabel, d.keyPlaceholder, !!d.keys), cell('value', value, d.valueLabel, d.valuePlaceholder, !!d.values));
                if (d.deletable || d.reorderable) {
                    const td = el('td', 'fi-fo-key-value-actions');
                    const button = (attr, label, path, danger) => { const b = el('button', 'fi-icon-btn' + (danger ? ' fi-danger' : ''), { type: 'button', [attr]: true, 'aria-label': label }); b.innerHTML = icon(path); td.append(b); };
                    if (d.reorderable) { button('data-fi-kv-up', 'Move row up', icons.up); button('data-fi-kv-down', 'Move row down', icons.down); }
                    if (d.deletable) button('data-fi-kv-delete', 'Delete row', icons.trash, true);
                    tr.append(td);
                }
                return tr;
            };
            const render = () => { const pairs = Object.entries(parse(state.value || '{}', {})); body.replaceChildren(...pairs.map(([k, v]) => row(k, String(v ?? '')))); };
            root.addEventListener('input', event => { if (event.target.matches('[data-fi-kv]')) write(); });
            root.addEventListener('click', event => {
                const target = event.target.closest('button'); if (!target || !root.contains(target)) return;
                const tr = target.closest('tr');
                if (target.matches('[data-fi-kv-add]')) { const added = row('', ''); body.append(added); $(added, 'input:not([readonly])')?.focus(); }
                else if (target.matches('[data-fi-kv-delete]')) { tr.remove(); write(); }
                else if (target.matches('[data-fi-kv-up]') && tr.previousElementSibling) { tr.previousElementSibling.before(tr); write(); }
                else if (target.matches('[data-fi-kv-down]') && tr.nextElementSibling) { tr.nextElementSibling.after(tr); write(); }
            });
            return { sync() { const current = {}; for (const [k, v] of rows()) if (k.trim() !== '' && !(k in current)) current[k] = v; if (JSON.stringify(current) !== JSON.stringify(parse(state.value || '{}', {}))) render(); } };
        },

        // ---- checkbox list, multiple toggle buttons ----
        'checkbox-list'(root) {
            const state = stateOf(root);
            const boxes = () => own(root, '[data-fi-option]');
            const write = () => emit(state, JSON.stringify(boxes().filter(b => b.checked).map(b => b.value)));
            root.addEventListener('change', event => { if (event.target.matches('[data-fi-option]')) write(); });
            root.addEventListener('click', event => {
                const bulk = event.target.closest('[data-fi-bulk]'); if (!bulk) return;
                for (const box of boxes()) if (!box.disabled && !box.closest('[hidden]')) box.checked = bulk.dataset.fiBulk === 'all';
                write();
            });
            const search = $(root, '[data-fi-search]');
            search?.addEventListener('input', () => {
                const term = search.value.trim().toLowerCase(); let shown = 0;
                for (const option of own(root, '[data-search]')) { const match = option.dataset.search.includes(term); option.hidden = !match; shown += match; }
                const empty = $(root, '.fi-fo-checkbox-list-empty'); if (empty) empty.hidden = shown > 0;
            });
            return { sync() { const values = parse(state.value || '[]', []).map(String); for (const box of boxes()) box.checked = values.includes(box.value); } };
        },

        // ---- searchable / multiple select (DotBlaze.UI combobox) ----
        select(root) {
            if (!window.DotBlazeCombobox) load('ui-combobox.js').catch(console.error);
            const state = stateOf(root), select = $(root, 'select[data-fi-multiple]');
            select?.addEventListener('change', () => emit(state, JSON.stringify([...select.selectedOptions].map(o => o.value))));
            return {};
        },

        // ---- rich editor (Quill) ----
        'rich-editor'(root) {
            const state = stateOf(root), host = $(root, '.fi-fo-rich-editor-content');
            let quill, last = state.value;
            Promise.all([load('vendor.quill.css'), load('vendor.quill.js')]).then(() => {
                host.innerHTML = '';
                quill = new window.Quill(host, { theme: 'snow', modules: { toolbar: false }, placeholder: root.dataset.placeholder || '', readOnly: !!root.dataset.readonly });
                if (last) quill.setContents(quill.clipboard.convert({ html: last }), 'silent');
                quill.root.setAttribute('role', 'textbox'); quill.root.setAttribute('aria-multiline', 'true');
                quill.root.setAttribute('aria-labelledby', root.dataset.label);
                if (root.dataset.describedby) quill.root.setAttribute('aria-describedby', root.dataset.describedby);
                quill.on('text-change', () => { last = quill.getLength() <= 1 ? '' : quill.getSemanticHTML(); emit(state, last); });
                const refresh = () => { const format = quill.getFormat(); for (const tool of own(root, '[data-fi-format]')) tool.classList.toggle('fi-active', !!active(tool.dataset.fiFormat, format)); };
                quill.on('selection-change', refresh); quill.on('text-change', refresh);
                root.classList.add('fi-ready'); root._fiReady = true;
            }).catch(console.error);
            const active = (name, f) => ({ bold: f.bold, italic: f.italic, underline: f.underline, strike: f.strike, link: f.link, h2: f.header === 2, h3: f.header === 3, blockquote: f.blockquote, codeBlock: f['code-block'], bulletList: f.list === 'bullet', orderedList: f.list === 'ordered' })[name];
            root.addEventListener('mousedown', event => { if (event.target.closest('[data-fi-format]')) event.preventDefault(); });
            root.addEventListener('click', event => {
                const tool = event.target.closest('[data-fi-format]'); if (!tool || !quill) return;
                const name = tool.dataset.fiFormat, f = quill.getFormat();
                switch (name) {
                    case 'undo': quill.history.undo(); break;
                    case 'redo': quill.history.redo(); break;
                    case 'link': { const url = f.link ? false : prompt('Link URL', 'https://'); if (url !== null) quill.format('link', url || false, 'user'); break; }
                    case 'h2': case 'h3': { const level = name === 'h2' ? 2 : 3; quill.format('header', f.header === level ? false : level, 'user'); break; }
                    case 'codeBlock': quill.format('code-block', !f['code-block'], 'user'); break;
                    case 'bulletList': quill.format('list', f.list === 'bullet' ? false : 'bullet', 'user'); break;
                    case 'orderedList': quill.format('list', f.list === 'ordered' ? false : 'ordered', 'user'); break;
                    default: quill.format(name, !f[name], 'user');
                }
            });
            // setContents with converted HTML, not dangerouslyPasteHTML: pasting moves the selection and steals focus.
            return { sync() { if (quill && state.value !== last) { last = state.value; quill.setContents(last ? quill.clipboard.convert({ html: last }) : [], 'silent'); } } };
        },

        // ---- markdown editor ----
        markdown(root) {
            let area = $(root, 'textarea'); const preview = $(root, '.fi-fo-markdown-editor-preview');
            const wrap = (before, after = before, placeholder = 'text') => {
                const { selectionStart: s, selectionEnd: e, value } = area;
                const selected = value.slice(s, e) || placeholder;
                area.setRangeText(before + selected + after, s, e, 'end');
                area.setSelectionRange(s + before.length, s + before.length + selected.length);
            };
            const prefix = mark => {
                const { selectionStart: s, selectionEnd: e, value } = area;
                const start = value.lastIndexOf('\n', s - 1) + 1;
                const lines = value.slice(start, e).split('\n').map((line, i) => (typeof mark === 'function' ? mark(i) : mark) + line).join('\n');
                area.setRangeText(lines, start, e, 'end');
            };
            const actions = {
                bold: () => wrap('**'), italic: () => wrap('_'), strike: () => wrap('~~'), link: () => wrap('[', '](https://)', 'link text'),
                heading: () => prefix('## '), blockquote: () => prefix('> '), bulletList: () => prefix('- '), orderedList: () => prefix(i => (i + 1) + '. '),
                codeBlock: () => wrap('\n```\n', '\n```\n', 'code'), table: () => wrap('\n| Column | Column |\n| --- | --- |\n| ', ' | |\n', 'Cell'),
            };
            root.addEventListener('click', event => {
                area = $(root, 'textarea');
                const tool = event.target.closest('[data-fi-md]');
                if (tool) { area.focus(); actions[tool.dataset.fiMd]?.(); area.dispatchEvent(new Event('input', { bubbles: true })); return; }
                const tab = event.target.closest('[data-fi-md-tab]'); if (!tab) return;
                const mode = tab.dataset.fiMdTab;
                root.dataset.mode = mode;
                for (const t of own(root, '[data-fi-md-tab]')) t.setAttribute('aria-selected', String(t === tab));
                if (mode === 'preview') {
                    preview.textContent = 'Loading preview…';
                    Promise.all([load('vendor.marked.js'), load('vendor.purify.js')]).then(() => {
                        const html = window.marked.parse(area.value || '', { gfm: true, breaks: true });
                        preview.innerHTML = window.DOMPurify.sanitize(html) || '<p class="fi-fo-markdown-editor-empty">Nothing to preview.</p>';
                    }).catch(() => { preview.textContent = 'The preview could not be loaded.'; });
                }
            });
            return {};
        },

        // ---- code editor ----
        code(root) {
            // Listeners sit on the root and look the textarea up each time, so a morph that replaces it keeps working.
            const area = () => $(root, 'textarea'), gutter = () => $(root, '.fi-fo-code-editor-gutter');
            const lines = () => {
                const a = area(), g = gutter(); if (!a || !g) return;
                const count = Math.max(1, a.value.split('\n').length);
                if (g.dataset.count != count) { g.textContent = Array.from({ length: count }, (_, i) => i + 1).join('\n'); g.dataset.count = count; }
            };
            root.addEventListener('input', lines);
            root.addEventListener('scroll', event => { if (event.target === area()) gutter().scrollTop = event.target.scrollTop; }, true);
            root.addEventListener('keydown', event => {
                const a = area();
                if (event.target !== a || event.key !== 'Tab' || event.shiftKey || event.ctrlKey || event.metaKey || a.readOnly) return;
                event.preventDefault(); a.setRangeText('    ', a.selectionStart, a.selectionEnd, 'end');
                a.dispatchEvent(new Event('input', { bubbles: true }));
            });
            lines();
            return { sync: lines };
        },

        // ---- color picker ----
        color(root) {
            const text = $(root, '[data-fi-color-text]'), swatch = $(root, '[data-fi-swatch]'), format = root.dataset.format;
            const toRgb = hex => { const h = hex.replace('#', ''); const f = h.length === 3 ? [...h].map(c => c + c).join('') : h; return [0, 2, 4].map(i => parseInt(f.slice(i, i + 2), 16)); };
            const toHex = value => {
                value = (value || '').trim();
                if (/^#([0-9a-f]{3}){1,2}$/i.test(value)) return value.length === 4 ? '#' + [...value.slice(1)].map(c => c + c).join('') : value;
                let m = value.match(/^rgba?\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)/i);
                if (m) return '#' + m.slice(1, 4).map(n => Math.min(255, +n).toString(16).padStart(2, '0')).join('');
                m = value.match(/^hsl\(\s*(\d+)(?:deg)?\s*,\s*(\d+)%\s*,\s*(\d+)%/i);
                if (m) {
                    const [h, s, l] = [+m[1], +m[2] / 100, +m[3] / 100], a = s * Math.min(l, 1 - l);
                    const f = n => { const k = (n + h / 30) % 12; return Math.round(255 * (l - a * Math.max(-1, Math.min(k - 3, 9 - k, 1)))).toString(16).padStart(2, '0'); };
                    return '#' + f(0) + f(8) + f(4);
                }
                return null;
            };
            const fromHex = hex => {
                const [r, g, b] = toRgb(hex);
                if (format === 'rgb') return `rgb(${r}, ${g}, ${b})`;
                if (format === 'rgba') return `rgba(${r}, ${g}, ${b}, 1)`;
                if (format === 'hsl') {
                    const [R, G, B] = [r / 255, g / 255, b / 255], max = Math.max(R, G, B), min = Math.min(R, G, B), l = (max + min) / 2, d = max - min;
                    let h = 0, s = 0;
                    if (d) { s = d / (1 - Math.abs(2 * l - 1)); h = max === R ? ((G - B) / d) % 6 : max === G ? (B - R) / d + 2 : (R - G) / d + 4; h = Math.round(h * 60); if (h < 0) h += 360; }
                    return `hsl(${h}, ${Math.round(s * 100)}%, ${Math.round(l * 100)}%)`;
                }
                return hex;
            };
            const show = () => { const hex = toHex(text.value); if (hex) swatch.value = hex; swatch.parentElement.style.setProperty('--fi-swatch', text.value || 'transparent'); };
            swatch.addEventListener('input', () => { text.value = fromHex(swatch.value); text.dispatchEvent(new Event('input', { bubbles: true })); show(); });
            swatch.addEventListener('change', () => text.dispatchEvent(new Event('change', { bubbles: true })));
            text.addEventListener('input', show);
            show();
            return { sync: show };
        },

        // ---- slider ----
        slider(root) {
            const state = stateOf(root), inputs = own(root, 'input[type=range]'), min = +root.dataset.min, max = +root.dataset.max;
            const paint = () => {
                const values = inputs.map(i => +i.value), pct = v => ((v - min) / (max - min)) * 100;
                const track = $(root, '.fi-fo-slider-track');
                track.style.setProperty('--fi-from', (inputs.length > 1 ? pct(Math.min(...values)) : 0) + '%');
                track.style.setProperty('--fi-to', pct(Math.max(...values)) + '%');
                inputs.forEach((input, i) => { const out = $(root, `[data-fi-output="${i}"]`); if (out) out.textContent = input.value; });
            };
            root.addEventListener('input', event => {
                if (event.target.type !== 'range') return;
                if (state && inputs.length > 1) {
                    let [a, b] = inputs.map(i => +i.value);
                    if (a > b) { if (event.target === inputs[0]) inputs[0].value = a = b; else inputs[1].value = b = a; }
                    emit(state, JSON.stringify([String(a), String(b)]));
                }
                paint();
            });
            paint();
            return {
                sync() {
                    if (state && inputs.length > 1) { const v = parse(state.value || '[]', []); if (v.length === 2) { inputs[0].value = v[0]; inputs[1].value = v[1]; } }
                    paint();
                }
            };
        },

        // ---- date / time picker (flatpickr) ----
        date(root) {
            const state = stateOf(root), input = $(root, '[data-fi-picker-input]'), d = root.dataset;
            const time = d.mode !== 'date', date = d.mode !== 'time', seconds = d.seconds === 'true';
            const iso = date ? (time ? 'Y-m-d\\TH:i' + (seconds ? ':S' : '') : 'Y-m-d') : 'H:i' + (seconds ? ':S' : '');
            let picker;
            Promise.all([load('vendor.flatpickr.css'), load('vendor.flatpickr.js')]).then(() => {
                picker = window.flatpickr(input, {
                    enableTime: time, noCalendar: !date, enableSeconds: time && seconds, time_24hr: true, allowInput: true,
                    dateFormat: d.format || iso.replace('\\T', ' '), minDate: d.min || null, maxDate: d.max || null, disable: parse(d.disabledDates || '[]', []),
                    locale: d.firstDay ? { firstDayOfWeek: +d.firstDay } : undefined, defaultDate: state.value || null,
                    parseDate: (text, format) => window.flatpickr.parseDate(text, format) || window.flatpickr.parseDate(text, iso),
                    onChange: dates => emit(state, dates[0] ? window.flatpickr.formatDate(dates[0], iso) : ''),
                    onClose: (dates, text) => { if (!text) emit(state, ''); },
                });
                root.classList.add('fi-ready'); root._fiReady = true;
            }).catch(console.error);
            return { sync() { if (!picker) return; const current = picker.selectedDates[0] ? window.flatpickr.formatDate(picker.selectedDates[0], iso) : ''; if (current !== state.value) picker.setDate(state.value || null, false, iso); } };
        },

        // ---- file upload previews ----
        'file-upload'(root) {
            const input = $(root, '[data-fi-file-input]'), list = $(root, '.fi-fo-file-upload-pending'), zone = $(root, '.fi-fo-file-upload-dropzone');
            const size = bytes => bytes < 1024 ? bytes + ' B' : bytes < 1048576 ? (bytes / 1024).toFixed(1) + ' KB' : (bytes / 1048576).toFixed(1) + ' MB';
            const urls = [];
            const render = () => {
                urls.splice(0).forEach(URL.revokeObjectURL);
                list.replaceChildren(...[...(input.files || [])].map(file => {
                    const item = el('li', 'fi-fo-file-upload-file fi-pending' + (file.type.startsWith('image/') ? ' fi-image' : ''));
                    if (file.type.startsWith('image/')) { const url = URL.createObjectURL(file); urls.push(url); item.append(el('img', 'fi-fo-file-upload-thumb', { src: url, alt: '' })); }
                    const info = el('span', 'fi-fo-file-upload-file-info'), name = el('span', 'fi-fo-file-upload-file-name'), meta = el('span', 'fi-fo-file-upload-file-size');
                    name.textContent = file.name; meta.textContent = size(file.size) + ' · ready to save';
                    info.append(name, meta); item.append(info);
                    return item;
                }));
            };
            input.addEventListener('change', render);
            input.addEventListener('live:upload-progress', event => list.style.setProperty('--fi-progress', (event.detail.progress || 0) + '%'));
            for (const type of ['dragenter', 'dragover']) zone.addEventListener(type, () => zone.classList.add('fi-dragging'));
            for (const type of ['dragleave', 'drop']) zone.addEventListener(type, () => zone.classList.remove('fi-dragging'));
            return { sync() { if (!input.files?.length && list.childElementCount) render(); } };
        },
    };

    // Small behaviors that need no state of their own.
    document.addEventListener('click', event => {
        const reveal = event.target.closest('[data-fi-reveal]');
        if (reveal) {
            const input = document.getElementById(reveal.dataset.fiReveal);
            const shown = input.type === 'password';
            input.type = shown ? 'text' : 'password';
            reveal.setAttribute('aria-pressed', String(shown));
            reveal.setAttribute('aria-label', shown ? 'Hide password' : 'Show password');
            reveal.classList.toggle('fi-revealed', shown);
        }
        const collapse = event.target.closest('[data-fi-item-collapse]');
        if (collapse) {
            const item = collapse.closest('.fi-fo-repeater-item');
            const collapsed = item.classList.toggle('fi-collapsed');
            collapse.setAttribute('aria-label', collapsed ? 'Expand item' : 'Collapse item');
            collapse.setAttribute('aria-expanded', String(!collapsed));
        }
        for (const menu of document.querySelectorAll('details.fi-fo-builder-add[open]')) if (!menu.contains(event.target) || event.target.closest('[role=menuitem]')) menu.removeAttribute('open');
    });
    document.addEventListener('change', event => {
        const box = event.target.closest?.('[data-fi-bool]');
        if (box) emit(document.getElementById(box.dataset.fiBool), box.checked ? 'true' : 'false');
    });
    const autosize = area => { area.style.height = 'auto'; area.style.height = area.scrollHeight + 2 + 'px'; };
    const mask = (input) => {
        const pattern = input.dataset.fiMask, raw = input.value.replace(/[^0-9a-zA-Z]/g, '');
        let out = '', r = 0;
        for (const p of pattern) {
            if (r >= raw.length) break;
            if (p === '9' || p === 'a' || p === '*') {
                while (r < raw.length && !(p === '*' || (p === '9' ? /\d/ : /[a-zA-Z]/).test(raw[r]))) r++;
                if (r < raw.length) out += raw[r++];
            } else out += p;
        }
        if (out !== input.value) input.value = out;
    };
    document.addEventListener('input', event => {
        const target = event.target;
        if (target.matches?.('textarea[data-fi-autosize]')) autosize(target);
        if (target.matches?.('input[data-fi-mask]') && !target._fiMasking) { target._fiMasking = true; mask(target); target._fiMasking = false; }
    }, true);

    function scan() {
        for (const root of document.querySelectorAll('[data-fi-field]')) {
            const kind = root.dataset.fiField;
            if (!widgets[kind]) continue;
            if (root._fiReady && !root.classList.contains('fi-ready')) root.classList.add('fi-ready');
            if (root._fi?.kind === kind) { try { root._fi.sync?.(); } catch (e) { console.error(e); } continue; }
            try { root._fi = Object.assign({ kind }, widgets[kind](root)); } catch (e) { console.error('[panel forms]', kind, e); }
        }
        for (const area of document.querySelectorAll('textarea[data-fi-autosize]')) if (area.offsetParent) autosize(area);
    }
    let queued = false;
    const schedule = () => { if (queued) return; queued = true; requestAnimationFrame(() => { queued = false; scan(); }); };
    const start = () => {
        scan();
        new MutationObserver(schedule).observe(document.body, { childList: true, subtree: true });
        window.Live?.hook?.('morph.updated', schedule);
    };
    window.DotBlazeForms = { scan, load, emit };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start, { once: true }); else start();
})();
