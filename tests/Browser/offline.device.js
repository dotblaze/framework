// Connect to a dedicated Chrome test profile over a loopback-only CDP forward.
const assert = require('node:assert/strict');
const { chromium } = require('playwright');

(async () => {
    const origin = new URL(process.env.BASE_URL || 'http://127.0.0.1:5077');
    assert.equal(origin.hostname, '127.0.0.1');
    const port = Number(process.env.DEVICE_CDP_PORT || 9222);
    assert.ok(Number.isInteger(port) && port > 0 && port <= 65535);
    const browser = await chromium.connectOverCDP('http://127.0.0.1:' + port, { noDefaults: true });
    try {
        const context = browser.contexts()[0];
        const page = await context.newPage();
        try {
            page.setDefaultTimeout(15000);
            await page.goto(origin.origin + '/offline/index.html');
            await page.waitForFunction(() => navigator.serviceWorker?.controller != null);
            const { scope, paths, agent } = await page.evaluate(async () => {
                const registration = await navigator.serviceWorker.ready;
                const cache = await caches.open('dotblaze-public-v1');
                return {
                    scope: registration.scope,
                    paths: (await cache.keys()).map(r => r.url).sort(),
                    agent: navigator.userAgent
                };
            });
            assert.equal(scope, origin.origin + '/offline/');
            assert.deepEqual(paths, ['icon.svg', 'index.html', 'install.v1.js', 'manifest.webmanifest'].map(file => scope + file));
            // Limit network emulation to this tab. Closing the tab releases the CDP session.
            const session = await context.newCDPSession(page);
            await session.send('Network.enable');
            await session.send('Network.emulateNetworkConditions', {
                offline: true, latency: 0, downloadThroughput: 0, uploadThroughput: 0
            });
            await page.reload();
            await page.getByText('Offline. Connect before making changes.').waitFor();
            assert.equal(await page.evaluate(() => fetch('/api/user', { cache: 'no-store', credentials: 'omit' })
                .then(() => true, () => false)), false);
            console.log('Public cache and offline reload passed with simulated disconnection on ' + agent);
        } finally { await page.close(); }
    } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
