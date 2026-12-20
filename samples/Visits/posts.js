import styles from './posts.css';

// Keep each starter self-contained in its versioned entry bundle.
const sheet = document.createElement('style');
sheet.textContent = styles;
document.head.append(sheet);

export function boot(update) {
    const state = { page: JSON.parse(document.querySelector('#page').textContent), error: '', edit: {}, busy: false };
    const headers = () => ({
        'X-DotBlaze-Visit': '1', 'X-DotBlaze-Version': state.page.version,
        'RequestVerificationToken': state.page.token, Accept: 'application/json'
    });
    state.error = state.page.shared.flash || '';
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
            state.error = page.shared.flash || '';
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
        // The editor sits above the post list on narrow screens.
        requestAnimationFrame(() => document.querySelector('#composer input')?.focus());
    };
    state.save = async data => {
        if (state.busy) return;
        state.busy = true;
        update();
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
    const { page, edit, busy } = client;
    const posts = page.props.posts;
    const engine = location.pathname.split('/').at(-1);
    const button = (label, action, kind) =>
        h('button', { type: 'button', onClick: action, disabled: busy, 'data-action': kind }, label);
    const field = (tag, name, placeholder, maxLength) => h('label', null, name, h(tag, {
        name, placeholder, maxLength, value: edit[name] || '',
        onInput: e => client.change({ ...edit, [name]: e.target.value })
    }));
    const wordCount = (edit.body || '').match(/\S+/g)?.length || 0;
    const row = post => h('li', { key: post.id, 'aria-current': edit.id === post.id ? 'true' : 'false' },
        h('div', null, h('strong', null, post.title), h('p', null, post.body?.slice(0, 120))),
        h('aside', null,
            button('Edit', () => client.select(post), 'edit'),
            button('Delete', () => client.save({ ...post, delete: true }), 'delete')));
    return h('div', { id: 'desk' },
        h('header', null, h('div', null,
            h('a', { href: '/', 'data-brand': '' }, 'DotBlaze'),
            h('span', { 'data-client': '' }, engine.replace('-', ' · ')),
            h('a', { href: '/settings' }, page.shared.email),
            h('form', { action: '/logout', method: 'post' },
                h('input', { type: 'hidden', name: '__RequestVerificationToken', value: page.token }),
                h('button', { type: 'submit' }, 'Sign out')))),
        h('div', { id: 'workspace' },
            h('h1', null, 'Posts'),
            h('div', { id: 'columns' },
                h('form', { id: 'composer', onSubmit: e => { e.preventDefault(); if (!busy) client.save(edit); } },
                    h('h2', null, edit.id ? 'Edit post' : 'New post'),
                    field('input', 'title', 'Give your post a title', 150),
                    field('textarea', 'body', 'Start writing…', 5000),
                    h('div', { id: 'controls' },
                        h('small', null, wordCount + (wordCount === 1 ? ' word' : ' words')),
                        edit.id ? button('Cancel', () => client.select(null), 'cancel') : null,
                        h('button', { type: 'submit', disabled: busy }, edit.id ? 'Update' : 'Create')),
                    h('p', { role: 'status' }, client.error)),
                h('section', { id: 'library' },
                    h('h2', null, 'Your posts', h('span', null, posts.length)),
                    posts.length === 0 ? h('p', null, 'Your first post will appear here.') : null,
                    h('ul', null, posts.map(row))))));
}
