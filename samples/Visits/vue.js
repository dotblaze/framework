import { createApp, h, shallowRef } from 'vue';
import { boot, render } from './posts.js';

createApp({
    setup() {
        const tick = shallowRef(0);
        const client = boot(() => tick.value++);
        return () => { void tick.value; return render(h, client); };
    }
}).mount('#app');
