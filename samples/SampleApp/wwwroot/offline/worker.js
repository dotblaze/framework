const cacheName = 'dotblaze-public-v1';
const urls = ['index.html', 'icon.svg', 'manifest.webmanifest', 'install.v1.js']
    .map(path => new URL(path, self.registration.scope).href);
self.addEventListener('install', event => event.waitUntil((async () => {
    const cache = await caches.open(cacheName);
    await cache.addAll(urls.map(url => new Request(url, { credentials: 'omit', redirect: 'error' })));
})()));
self.addEventListener('activate', event => event.waitUntil((async () => {
    for (const key of await caches.keys())
        if (key.startsWith('dotblaze-public-') && key !== cacheName) await caches.delete(key);
    await self.clients.claim();
})()));
self.addEventListener('fetch', event => {
    const request = event.request;
    if (request.method !== 'GET' || !urls.includes(request.url)) return;
    event.respondWith((async () => {
        const cache = await caches.open(cacheName);
        return await cache.match(request.url) || fetch(request);
    })());
});
