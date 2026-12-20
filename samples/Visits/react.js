import { createElement, useState } from 'react';
import { createRoot } from 'react-dom/client';
import { boot, render } from './posts.js';

function Posts() {
    const [, update] = useState(0);
    const [client] = useState(() => boot(() => update(x => x + 1)));
    return render(createElement, client);
}
createRoot(document.querySelector('#app')).render(createElement(Posts));
