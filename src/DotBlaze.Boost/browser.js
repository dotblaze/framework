// Added to pages in development by DotBlaze.Boost: sends errors and console messages to the application, for the browser-logs tool.
(() => {
    const queue = [];
    let timer;
    const text = value => {
        if (value instanceof Error) return value.stack || String(value);
        if (typeof value === 'string') return value;
        try { return JSON.stringify(value) ?? String(value); } catch { return String(value); }
    };
    const flush = () => {
        clearTimeout(timer);
        timer = undefined;
        if (queue.length) navigator.sendBeacon('/_dotblaze/boost/browser-logs', JSON.stringify(queue.splice(0, 50)));
        if (queue.length) timer = setTimeout(flush, 500);
    };
    const add = (level, message) => {
        if (queue.length >= 200) return;
        queue.push({ level, message: message.slice(0, 4000), url: location.href });
        timer ??= setTimeout(flush, 500);
    };
    for (const level of ['error', 'warn', 'info', 'log', 'debug']) {
        const original = console[level];
        console[level] = (...values) => { original.apply(console, values); add(level, values.map(text).join(' ')); };
    }
    addEventListener('error', e => add('error', e.error ? text(e.error) : `${e.message} (${e.filename}:${e.lineno})`));
    addEventListener('unhandledrejection', e => add('error', 'Unhandled rejection: ' + text(e.reason)));
    addEventListener('pagehide', flush);
})();
