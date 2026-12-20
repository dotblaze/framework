export function boot(update) {
    const state = { page: JSON.parse(document.querySelector('#page').textContent), error: '', edit: {}, busy: false };
    const headers = () => ({
        'X-DotBlaze-Visit': '1', 'X-DotBlaze-Version': state.page.version,
        'RequestVerificationToken': state.page.token, Accept: 'application/json'
    });
    let revision = 0;
    const selected = () => {
        const id = new URL(location.href).searchParams.get('edit');
        return { ...state.page.props.posts.find(post => String(post.id) === id) };
    };
    state.edit = selected();
    async function visit() {
        const request = ++revision;
        try {
            const response = await fetch(location.href, { headers: headers(), cache: 'no-store' });
            if (request !== revision) return;
            if (!response.ok || response.redirected) return location.reload();
            const page = await response.json();
            if (request !== revision) return;
            if (page.shared.email !== state.page.shared.email) return location.reload();
            state.page = page;
            state.edit = selected();
            state.error = '';
        } catch {
            if (request === revision) state.error = 'Connect to refresh posts.';
        }
        update();
    }
    state.select = post => {
        if (state.busy) return;
        revision++;
        const url = new URL(location.href);
        if (post) url.searchParams.set('edit', post.id);
        else url.searchParams.delete('edit');
        history.pushState(null, '', url);
        state.error = '';
        state.change(post || {});
    };
    state.save = async data => {
        if (state.busy) return;
        state.busy = true;
        try {
            const response = await fetch('/_visit/save', {
                method: 'POST', headers: { ...headers(), 'Content-Type': 'application/json' }, body: JSON.stringify(data)
            });
            if (response.status === 422) state.error = (await response.json()).error;
            else if (!response.ok || response.redirected) location.reload();
            else {
                const url = new URL(location.href);
                url.searchParams.delete('edit');
                history.replaceState(null, '', url);
                await visit();
                if (!state.error) state.error = data.delete ? 'Post deleted.' : 'Post saved.';
            }
        } catch { state.error = 'Connect to the network to save changes.'; }
        finally { state.busy = false; update(); }
    };
    state.change = edit => { state.edit = { ...edit }; update(); };
    window.addEventListener('pageshow', event => { if (event.persisted) location.reload(); });
    window.addEventListener('popstate', () => visit());
    return state;
}

export function render(h, client) {
    const { page, edit } = client;
    const button = (label, action) => h('button', { type: 'button', onClick: action }, label);
    const field = (tag, name) => h('label', null, name, h(tag, {
        name, value: edit[name] || '', onInput: e => client.change({ ...edit, [name]: e.target.value })
    }));
    return h('section', null,
        h('h1', null, 'Posts'),
        h('a', { href: '/settings' }, page.shared.email),
        h('form', { action: '/logout', method: 'post' },
            h('input', { type: 'hidden', name: '__RequestVerificationToken', value: page.token }),
            h('button', { type: 'submit' }, 'Sign out')),
        h('form', { onSubmit: e => { e.preventDefault(); client.save(edit); } },
            field('input', 'title'), field('textarea', 'body'),
            h('button', { type: 'submit', disabled: client.busy }, edit.id ? 'Update' : 'Create'),
            edit.id ? button('Cancel', () => client.select(null)) : null),
        h('p', { role: 'status' }, client.error),
        h('ul', null, page.props.posts.map(post => h('li', { key: post.id }, post.title,
            button('Edit', () => client.select(post)), button('Delete', () => client.save({ ...post, delete: true })))))
    );
}
