// The two official adapters share the same editing behavior and post renderer.
export function editor(router, page, update) {
    const id = new URL(page.url, location.origin).searchParams.get('edit');
    const state = {
        edit: { ...page.props.posts.find(post => String(post.id) === id) },
        busy: false,
        change(edit) { state.edit = edit; update(); },
        select(post) {
            if (!state.busy) router.get(location.pathname, post ? { edit: post.id } : {});
        },
        save(data) {
            if (state.busy) return;
            state.busy = true;
            update();
            router.post('/_visit/save', { ...data, client: state.page.props.client }, {
                headers: { RequestVerificationToken: state.page.token },
                preserveState: 'errors',
                replace: true,
                onFinish() { state.busy = false; update(); }
            });
        }
    };
    return state;
}

export function current(state, props) {
    state.page = { props, shared: props.user, token: props.csrfToken };
    state.error = props.errors.post || props.status || '';
    return state;
}

export function configure(router) {
    // Blade login and CSRF failures return ordinary HTML, outside the Inertia page protocol.
    router.on('invalid', event => {
        event.preventDefault();
        location.reload();
    });
    window.addEventListener('pageshow', event => { if (event.persisted) location.reload(); });
}
