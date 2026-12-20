import { editForm } from '/tools/form.js';
import { mountGrid } from '/tools/grid.js';
import { editRecipe } from '/tools/automation.js';

const root = document.querySelector('#tools');
const find = selector => root.querySelector(selector);
const feedback = message => { find('#feedback').textContent = message; };
const error = reason => feedback(reason.message);
async function api(path, body) {
    const response = await fetch(root.dataset.api + path, {
        method: body ? 'POST' : 'GET',
        headers: { ...(body instanceof FormData ? {} : { 'Content-Type': 'application/json' }), Accept: 'application/json',
            RequestVerificationToken: find('[name="__RequestVerificationToken"]').value },
        body: body instanceof FormData ? body : JSON.stringify(body)
    });
    if (response.status === 409) throw Error('Conflict. Another user saved changes. Review the latest version.');
    if (!response.ok) throw Error('Request failed (' + response.status + '). Check access and values.');
    return response.json();
}

function displayForm({ fields, revision }) {
    const form = find('#request');
    const controls = new Map();
    find('#questions').replaceChildren();
    for (const field of fields) {
        const label = document.createElement('label');
        label.textContent = field.name;
        const input = document.createElement('input');
        input.type = field.type === 'integer' ? 'number' : field.type;
        input.required = field.required;
        input.maxLength = 1000;
        controls.set(field.name, input);
        label.append(input);
        find('#questions').append(label);
    }
    form.oninput = () => {
        for (const field of fields) {
            const parent = controls.get(field.dependsOn);
            const input = controls.get(field.name);
            input.disabled = Boolean(parent && (parent.disabled || parent.value !== field.equalsValue));
            input.parentNode.hidden = input.disabled;
        }
    };
    form.oninput();
    const button = form.querySelector('button');
    button.disabled = !fields.length;
    form.onsubmit = async event => {
        event.preventDefault();
        button.disabled = true;
        try {
            const values = Object.fromEntries([...controls].filter(([, input]) => !input.disabled)
                .map(([key, input]) => [key, input.value]));
            const result = await api('/answers', { values, revision });
            feedback('Saved answer ' + result.id);
            form.reset();
            form.oninput();
            displayInbox(await api('/schema'));
        } catch (reason) { error(reason); }
        finally { button.disabled = false; }
    };
}

let unmount;
function displayInbox({ review, count }) {
    if (!review) return;
    find('#inbox').hidden = false;
    const host = find('#rows');
    unmount?.();
    if (!count) return;
    unmount = mountGrid(host, { count, columns: [{ name: 'answer', locked: true }, { name: 'note' }],
        load: (start, size) => api('/grid?start=' + start + '&size=' + size),
        save: async batch => { await api('/grid', batch); feedback('Notes saved.'); }, onError: error });
    async function open(event) {
        if (!event.target.readOnly) return;
        try {
            const { answer } = await api('/answers/' + event.target.value);
            find('#details').textContent = JSON.stringify(answer, null, 2);
        } catch (reason) { error(reason); }
    }
    host.ondblclick = open;
    host.onkeydown = event => { if (event.key === 'Enter') open(event); };
}

function refreshDiscussion({ discussion, members }) {
    const form = find('#comment');
    const options = form.querySelector('select');
    options.length = 1;
    for (const id of members) options.add(new Option('Member #' + id, id));
    find('#comments').replaceChildren(...discussion.value.map(comment => {
        const line = document.createElement('li');
        line.textContent = comment.author + ' — ' + comment.text;
        return line;
    }));
    form.onsubmit = async event => {
        event.preventDefault();
        try {
            await api('/comments', { text: form.querySelector('input').value, revision: discussion.revision,
                mention: options.value ? Number(options.value) : null });
            form.reset();
            refreshDiscussion(await api('/schema'));
        } catch (reason) { error(reason); }
    };
}

async function media(page) {
    const files = await api('/media?page=' + page);
    find('#files').replaceChildren(...files.map(file => {
        const line = document.createElement('li');
        const link = document.createElement('a');
        link.href = root.dataset.api + '/media/' + file.id;
        link.textContent = file.filename;
        line.append(link);
        return line;
    }));
    find('#previous').disabled = page === 1;
    find('#next').disabled = files.length < 50;
    find('#previous').onclick = () => media(page - 1).catch(error);
    find('#next').onclick = () => media(page + 1).catch(error);
}

async function start() {
    const state = await api('/schema');
    displayForm(state);
    displayInbox(state);
    refreshDiscussion(state);
    await media(1);
    if (!state.admin) return;
    find('#design').hidden = false;
    const upload = find('#upload');
    upload.hidden = false;
    upload.onsubmit = async event => {
        event.preventDefault();
        try {
            await api('/media', new FormData(upload));
            upload.reset();
            await media(1);
        } catch (reason) { error(reason); }
    };
    editForm(find('#builder'), { ...state, publish: async (fields, revision) => {
        await api('/schema', { fields, revision });
        displayForm({ fields, revision: revision + 1 });
        return revision + 1;
    } });
    editRecipe(find('#rules'), {
        actions: [{ name: 'notify', label: 'Approved → notify applicant' },
            { name: 'return', label: 'Returned → notify applicant' },
            { name: 'reject', label: 'Rejected → notify applicant' }],
        steps: state.rules.overridden ? state.rules.value : ['notify'], revision: state.rules.revision,
        simulate: steps => api('/rules', { steps, revision: 0, simulate: find('#stage').value }),
        publish: async (steps, revision) => { await api('/rules', { steps, revision }); return revision + 1; }
    });
}
start().catch(error);
