// The server owns the available actions, their predicates and their permissions.
export function editRecipe(host, { actions, steps = [], revision, simulate, publish }) {
    let draft = [...steps];
    const list = document.createElement('ol');
    list.setAttribute('aria-label', 'Workflow steps');
    const status = document.createElement('p');
    status.setAttribute('role', 'status');
    const select = document.createElement('select');
    select.setAttribute('aria-label', 'Action');
    for (const { name, label } of actions) select.add(new Option(label, name));
    const button = (text, handler) => {
        const b = document.createElement('button');
        b.type = 'button';
        b.textContent = text;
        b.onclick = handler;
        return b;
    };
    const draw = () => {
        status.textContent = '';
        list.replaceChildren();
        draft.forEach((name, index) => {
            const item = document.createElement('li');
            const title = document.createElement('strong');
            title.textContent = actions.find(a => a.name === name)?.label ?? 'Unavailable';
            const move = offset => {
                if (index + offset < 0 || index + offset >= draft.length) return;
                draft.splice(index, 1);
                draft.splice(index + offset, 0, name);
                draw();
                list.children[index + offset].querySelector('button').focus();
            };
            item.append(title, button('Earlier', () => move(-1)), button('Later', () => move(1)),
                button('Remove', () => { draft.splice(index, 1); draw(); }));
            list.append(item);
        });
    };
    let pending = false;
    async function run(save) {
        if (pending || !draft.length) return;
        pending = true;
        host.inert = true;
        try {
            if (save) {
                revision = await publish([...draft], revision);
                status.textContent = 'Published revision ' + revision;
            } else status.textContent = (await simulate([...draft])).join(' → ') || 'No matches';
        } catch { status.textContent = 'Check permissions, actions and revision.'; }
        finally { pending = false; host.inert = false; }
    }
    host.replaceChildren(select, button('Add action', () => {
        if (select.value && draft.length < 32 && !draft.includes(select.value)) draft.push(select.value);
        draw();
    }), list, button('Simulate', () => run(false)), button('Publish', () => run(true)), status);
    draw();
}
