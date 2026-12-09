const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const path = require('node:path');
const fs = require('node:fs');
(async () => {
    const browser = await chromium.launch();
    try {
        const page = await browser.newPage();
        const errors = []; page.on('pageerror', e => errors.push(e.message));
        const options = { center: [0, 0], zoom: 3, tiles: 'http://maps.test/tiles/{z}/{x}/{y}.png', attribution: 'Test tiles', maxZoom: 19,
            photonUrl: 'http://maps.test/search', geo: false, preview: false, draggable: true, clickToPlace: true, latitudeField: 'Latitude', longitudeField: 'Longitude', addressField: 'Address' };
        const root = (id, config, style = '') => `<div id="${id}" data-db-map data-map-assets="/_components" data-map-options='${JSON.stringify(config)}' style="${style}">
            <input type="hidden" name="${id}" data-map-state value="null"><div><input data-map-search aria-label="Search address"><button type="button" data-map-search-button>Search</button><button type="button" data-map-clear>Clear</button></div>
            <div data-map-results></div><div data-map-host style="height:300px"></div><label>Latitude<input data-map-lat type="number"></label><label>Longitude<input data-map-lng type="number"></label><p data-map-status></p></div>`;
        await page.route('http://maps.test/**', route => {
            const url = new URL(route.request().url());
            if (url.pathname.startsWith('/_components/')) {
                const file = path.resolve(__dirname, '../../src/DotBlaze.Panel/assets', path.basename(url.pathname));
                return route.fulfill({ contentType: file.endsWith('.css') ? 'text/css' : 'text/javascript', body: fs.readFileSync(file) });
            }
            if (url.pathname === '/search') return route.fulfill({ json: { features: [{ geometry: { coordinates: [106.8272, -6.1754] }, properties: { name: '<img src=x onerror=alert(1)>', city: 'Jakarta' } }] } });
            if (url.pathname.startsWith('/tiles')) return route.fulfill({ contentType: 'image/png', body: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=', 'base64') });
            return route.fulfill({ contentType: 'text/html', body: '<!doctype html><html><body><form><input name="Latitude"><input name="Longitude"><input name="Address">' + root('point', options) + root('hidden', options, 'display:none') + root('geo', { ...options, geo: true, shapes: ['polygon', 'rectangle', 'polyline', 'marker'], maxShapes: 1 }) + '</form></body></html>' });
        });
        await page.goto('http://maps.test/');
        await page.addScriptTag({ path: path.resolve(__dirname, '../../src/DotBlaze.Panel/assets/components.js') });
        await page.waitForSelector('#point .leaflet-container');
        assert.equal(await page.evaluate(() => typeof window.L), 'undefined');
        assert.equal(await page.locator('#hidden .leaflet-container').count(), 0);
        await page.locator('#point [data-map-lat]').fill('-6.2');
        await page.locator('#point [data-map-lng]').fill('106.8'); await page.locator('#point [data-map-lng]').press('Tab');
        assert.deepEqual(JSON.parse(await page.locator('#point [data-map-state]').inputValue()), { lat: -6.2, lng: 106.8 });
        assert.equal(await page.locator('[name=Latitude]').inputValue(), '-6.2');
        await page.locator('#point [data-map-search]').fill('Jakarta'); await page.locator('#point [data-map-search-button]').click();
        await page.locator('#point [data-map-results] button').click();
        assert.equal(await page.locator('[name=Address]').inputValue(), '<img src=x onerror=alert(1)>, Jakarta');
        assert.equal(await page.locator('#point [data-map-results] img').count(), 0);
        await page.evaluate(() => { document.querySelector('#point [data-map-state]').value = '{"lat":12,"lng":34}'; DotBlazeMaps.scan(); });
        assert.equal(await page.locator('#point [data-map-lat]').inputValue(), '12');
        await page.evaluate(() => { document.querySelector('#hidden').style.display = ''; });
        await page.locator('#hidden').scrollIntoViewIfNeeded(); await page.waitForSelector('#hidden .leaflet-container');
        await page.locator('#geo').scrollIntoViewIfNeeded(); await page.waitForSelector('#geo .leaflet-draw-draw-marker');
        await page.locator('#geo .leaflet-draw-draw-marker').click();
        await page.locator('#geo [data-map-host]').click({ position: { x: 200, y: 150 } });
        const drawn = JSON.parse(await page.locator('#geo [data-map-state]').inputValue());
        assert.equal(drawn.features.length, 1); assert.equal(drawn.features[0].geometry.type, 'Point');
        assert.equal(await page.locator('#geo .leaflet-draw-draw-marker').count(), 0);
        await page.locator('#geo [data-map-clear]').click();
        assert.equal(JSON.parse(await page.locator('#geo [data-map-state]').inputValue()).features.length, 0);
        await page.evaluate(() => { document.querySelector('#point').dataset.mapReadonly = 'true'; DotBlazeMaps.scan(); });
        assert.equal(await page.locator('#point [data-map-lat]').isDisabled(), true);
        const frozen = await page.locator('#point [data-map-state]').inputValue();
        await page.locator('#point [data-map-host]').click({ position: { x: 150, y: 120 } });
        assert.equal(await page.locator('#point [data-map-state]').inputValue(), frozen);
        await page.evaluate(() => { document.querySelector('#point').dataset.mapReadonly = 'false'; DotBlazeMaps.scan(); });
        assert.equal(await page.locator('#point [data-map-lat]').isDisabled(), false);
        await page.route('http://maps.test/search**', route => route.fulfill({ status: 503, body: '' }));
        await page.locator('#point [data-map-search]').fill('Failure test');
        await page.locator('#point [data-map-search-button]').click();
        await page.waitForFunction(() => document.querySelector('#point [data-map-status]').textContent.includes('unavailable'));
        await page.locator('#geo').scrollIntoViewIfNeeded();
        await page.locator('#geo .leaflet-draw-draw-polygon').click();
        const canvas = page.locator('#geo [data-map-host]');
        const box = await canvas.boundingBox();
        for (const position of [{x:200,y:100},{x:400,y:100},{x:400,y:250}]) {
            await page.mouse.move(box.x + position.x, box.y + position.y, { steps: 5 });
            await page.mouse.down(); await page.mouse.up();
            await page.evaluate(() => new Promise(resolve => setTimeout(resolve, 100)));
        }
        await page.locator('#geo .leaflet-draw-actions a').filter({ hasText: 'Finish' }).click();
        const polygon = JSON.parse(await page.locator('#geo [data-map-state]').inputValue());
        assert.equal(polygon.features[0].geometry.type, 'Polygon');
        const ring = polygon.features[0].geometry.coordinates[0]; assert.deepEqual(ring[0], ring.at(-1));
        await page.evaluate(() => { document.querySelector('#hidden').remove(); DotBlazeMaps.scan(); });
        assert.deepEqual(errors, []);
        console.log('Maps: lazy assets, no global L, coordinates, split fields, search escaping, server sync, hidden container, drawing/maxShapes/clear, cleanup passed.');
    } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
