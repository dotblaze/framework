// Use with a server-side Grid<T> window and authorized batch action.
export function mountGrid(host, { count, columns, load, save, onError, height = 34 }) {
    const spacer = document.createElement('div');
    spacer.style.cssText = 'position:relative;height:' + count * height + 'px';
    host.style.overflow = 'auto';
    host.setAttribute('role', 'grid');
    host.setAttribute('aria-rowcount', count);
    host.replaceChildren(spacer);
    let epoch = 0, renderedStart = -1;
    async function draw(focus) {
        const seq = ++epoch;
        const start = Math.max(0, Math.floor(host.scrollTop / height) - 2);
        const size = Math.min(200, count - start, Math.ceil(host.clientHeight / height) + 5);
        if (size <= 0) return;
        const rows = await load(start, size);
        if (seq !== epoch) return;
        renderedStart = start;
        spacer.replaceChildren();
        rows.forEach((row, i) => {
            const line = document.createElement('div');
            line.style.cssText = 'position:absolute;display:flex;top:' + (start + i) * height + 'px;height:' + height + 'px';
            line.setAttribute('role', 'row');
            line.setAttribute('aria-rowindex', start + i + 1);
            spacer.append(line);
            columns.forEach(({ name, locked }, j) => {
                const input = document.createElement('input');
                input.setAttribute('aria-label', name);
                input.value = row.values[name] ?? '';
                input.readOnly = Boolean(locked);
                input.onkeydown = async e => {
                    const offset = { ArrowDown: 1, ArrowUp: -1 }[e.key];
                    if (!offset) return;
                    e.preventDefault();
                    const index = start + i + offset;
                    if (index < 0 || index >= count) return;
                    if (rows[i + offset]) line.parentNode.children[i + offset].children[j].focus();
                    else { host.scrollTop = index * height; await draw([index, j]); }
                };
                async function apply(matrix) {
                    try {
                        const batch = matrix.map((values, n) => {
                            const target = rows[i + n];
                            if (!target) throw Error('Paste within loaded rows.');
                            const fields = {};
                            values.forEach((value, k) => {
                                const col = columns[j + k];
                                if (!col || col.locked) throw Error('Column is locked.');
                                fields[col.name] = value;
                            });
                            return { id: target.id, revision: target.revision, values: fields };
                        });
                        await save(batch);
                    } catch (error) { onError(error); }
                    await draw().catch(onError);
                }
                input.onchange = () => apply([[input.value]]);
                input.onpaste = e => {
                    e.preventDefault();
                    apply(e.clipboardData.getData('text/plain').replace(/\r/g, '').replace(/\n$/, '').split('\n').map(s => s.split('\t')));
                };
                line.append(input);
                if (focus && focus[0] === start + i && focus[1] === j) input.focus();
            });
        });
    }
    const refresh = () => draw().catch(onError);
    const onScroll = () => {
        if (Math.max(0, Math.floor(host.scrollTop / height) - 2) !== renderedStart) refresh();
    };
    host.addEventListener('scroll', onScroll);
    refresh();
    return () => { ++epoch; host.removeEventListener('scroll', onScroll); host.replaceChildren(); };
}
