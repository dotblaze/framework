import { createElement, useState } from 'react';
import { createRoot } from 'react-dom/client';
import { createInertiaApp, router, usePage } from '@inertiajs/react';
import { configure, current, editor } from './inertia.js';
import { render } from './posts.js';

function Posts() {
    const page = usePage();
    const [, update] = useState(0);
    const [state] = useState(() => editor(router, page, () => update(x => x + 1)));
    return render(createElement, current(state, page.props));
}

configure(router);
createInertiaApp({
    resolve: name => ({ Posts })[name],
    setup: ({ el, App, props }) => createRoot(el).render(createElement(App, props))
});
