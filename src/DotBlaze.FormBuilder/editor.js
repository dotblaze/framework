// Local drafts with explicit publish. The host sends the schema and revision to Form.Publish.
export function editForm(host, { fields, revision, publish }) {
    let draft = structuredClone(fields), drag = -1;
    const status = document.createElement('p');
    status.setAttribute('role', 'status');
    const preview = document.createElement('fieldset');
    const editor = document.createElement('ol');
    const button = (label, click) => {
        const b = document.createElement('button');
        b.type = 'button';
        b.textContent = label;
        b.onclick = click;
        return b;
    };
    function move(from, to) {
        if (from < 0 || from >= draft.length || to < 0 || to >= draft.length) return;
        draft.splice(to, 0, draft.splice(from, 1)[0]);
        draw();
        editor.children[to].querySelector('input').focus();
    }
    function showPreview() {
        const controls = new Map();
        preview.replaceChildren();
        for (const field of draft) {
            const label = document.createElement('label');
            label.textContent = field.name;
            const input = document.createElement('input');
            input.type = field.type === 'integer' ? 'number' : field.type;
            input.required = field.required;
            label.append(input);
            preview.append(label);
            controls.set(field.name, input);
        }
        const refresh = () => {
            for (const field of draft) {
                const parent = controls.get(field.dependsOn);
                const input = controls.get(field.name);
                const hidden = Boolean(field.dependsOn && (!parent || parent.disabled || parent.value !== field.equalsValue));
                input.disabled = hidden;
                input.parentNode.hidden = hidden;
            }
        };
        preview.oninput = refresh;
        refresh();
    }
    function draw() {
        editor.replaceChildren();
        draft.forEach((field, i) => {
            const row = document.createElement('li');
            row.draggable = true;
            row.ondragstart = () => { drag = i; };
            row.ondragover = event => event.preventDefault();
            row.ondrop = event => { event.preventDefault(); move(drag, i); drag = -1; };
            row.ondragend = () => { drag = -1; };
            const type = document.createElement('select');
            type.setAttribute('aria-label', 'Type');
            for (const name of ['text', 'integer', 'email']) type.add(new Option(name, name));
            type.value = field.type;
            type.onchange = () => { field.type = type.value; showPreview(); };
            function property(key, title, checkbox = false) {
                const input = document.createElement('input');
                input.setAttribute('aria-label', title);
                input.type = checkbox ? 'checkbox' : 'text';
                if (checkbox) input.checked = field[key];
                else input.value = field[key] ?? '';
                input.oninput = () => { field[key] = checkbox ? input.checked : input.value || null; showPreview(); };
                const label = document.createElement('label');
                label.textContent = title;
                label.append(input);
                return label;
            }
            row.append(property('name', 'Field name'), type, property('required', 'Required', true),
                property('dependsOn', 'Depends on'), property('equalsValue', 'Equals'),
                button('Up', () => move(i, i - 1)), button('Down', () => move(i, i + 1)),
                button('Remove', () => { draft.splice(i, 1); draw(); }));
            editor.append(row);
        });
        showPreview();
    }
    const submit = button('Publish', async () => {
        submit.disabled = true;
        try {
            revision = await publish(structuredClone(draft), revision);
            status.textContent = 'Published revision ' + revision;
        } catch { status.textContent = 'Cannot publish. Check the fields and revision.'; }
        finally { submit.disabled = false; }
    });
    host.replaceChildren(editor, button('Add field', () => {
        draft.push({ name: 'field' + (draft.length + 1), type: 'text', required: false });
        draw();
    }), submit, status, preview);
    draw();
}
