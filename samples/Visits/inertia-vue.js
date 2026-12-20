import { createApp, h, shallowRef } from 'vue';
import { createInertiaApp, router, usePage } from '@inertiajs/vue3';
import { configure, current, editor } from './inertia.js';
import { render } from './posts.js';

const Posts = {
    inheritAttrs: false,
    setup() {
        const page = usePage();
        const tick = shallowRef(0);
        const state = editor(router, page, () => tick.value++);
        return () => { void tick.value; return render(h, current(state, page.props)); };
    }
};

configure(router);
createInertiaApp({
    resolve: name => ({ Posts })[name],
    setup: ({ el, App, props, plugin }) => createApp({ render: () => h(App, props) }).use(plugin).mount(el)
});
