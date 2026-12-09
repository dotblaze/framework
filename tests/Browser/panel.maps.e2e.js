const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const base = process.env.BASE_URL || 'http://localhost:5080';
(async () => {
    const browser = await chromium.launch();
    try {
        const context = await browser.newContext();
        await context.route('https://*.tile.openstreetmap.org/**', route => route.fulfill({ contentType: 'image/png', body: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=', 'base64') }));
        await context.route('https://photon.komoot.io/**', route => route.fulfill({ json: { features: [] } }));
        const register = await context.request.get(base + '/register');
        const token = (await register.text()).match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
        const stamp = Date.now();
        const email = `maps-${stamp}@example.test`;
        await context.request.post(base + '/register', { form: { __RequestVerificationToken: token, Name: 'Map test', Email: email, Password: 'maps-test-password-123', PasswordConfirmation: 'maps-test-password-123' } });
        const bytes = fs.readFileSync(process.env.SERVER_LOG);
        const log = bytes.toString(bytes[0] === 0xff && bytes[1] === 0xfe ? 'utf16le' : 'utf8');
        const links = [...log.matchAll(/https?:\/\/[^/\s]+(\/verify-email\/[^\s"<]+)/g)];
        assert.ok(links.length, 'Verification link logged');
        await context.request.get(base + links.at(-1)[1].replace(/=3D/g, '=').replace(/&amp;/g, '&'));
        const page = await context.newPage();
        const errors = []; page.on('pageerror', e => errors.push(e.message));
        await page.goto(base + '/admin/maps/create');
        await page.locator('[data-field=Name] input').fill(`Map E2E ${stamp}`);
        const map = page.locator('[data-field=Location]');
        await map.locator('.leaflet-container').waitFor();
        await page.addStyleTag({ content: '*, *::before, *::after { transition: none !important; }' });
        for (const theme of ['default', 'noir', 'sharp', 'soft']) for (const dark of [false, true]) {
            await page.evaluate(({ theme, dark }) => {
                document.documentElement.dataset.fiPanelTheme = theme;
                document.documentElement.classList.toggle('dark', dark);
            }, { theme, dark });
            const styles = await page.evaluate(() => {
                const style = selector => {
                    const s = getComputedStyle(document.querySelector(selector));
                    return { background: s.backgroundColor, color: s.color, radius: s.borderRadius, shadow: s.boxShadow, font: s.fontSize };
                };
                const reference = document.createElement('input'); reference.className = 'fi-input'; reference.id = 'map-theme-reference';
                document.querySelector('.form-actions').append(reference);
                const referenceInput = style('#map-theme-reference'); reference.remove();
                return {
                    button: style('[data-field=Location] [data-map-clear]'), referenceButton: style('.form-actions a.fi-btn'),
                    input: style('[data-field=Location] [data-map-search]'), referenceInput,
                    zoom: style('[data-field=Location] .leaflet-control-zoom-in'),
                    host: style('[data-field=Location] [data-map-host]'),
                };
            });
            assert.deepEqual(styles.button, styles.referenceButton, `${theme}/${dark}: map buttons match Panel`);
            assert.deepEqual(styles.input, styles.referenceInput, `${theme}/${dark}: map input matches Panel`);
            assert.equal(styles.zoom.background, styles.referenceButton.background, `${theme}/${dark}: zoom surface`);
            assert.equal(styles.zoom.color, styles.referenceButton.color, `${theme}/${dark}: zoom text`);
            assert.equal(styles.host.radius, styles.referenceButton.radius, `${theme}/${dark}: map radius`);
        }
        await page.evaluate(() => { document.documentElement.dataset.fiPanelTheme = 'default'; document.documentElement.classList.remove('dark'); });
        await map.locator('[data-map-lat]').fill('-6.2');
        await map.locator('[data-map-lng]').fill('106.8'); await map.locator('[data-map-lng]').press('Tab');
        const saved = page.waitForResponse(r => r.url().includes('/_live/update') && r.request().method() === 'POST');
        await page.getByRole('button', { name: 'Create record', exact: true }).click();
        assert.equal((await saved).status(), 200);
        await page.waitForURL(base + '/admin/maps');
        await page.getByText(`Map E2E ${stamp}`, { exact: true }).waitFor();
        await page.locator('.db-map .leaflet-container').first().waitFor();
        const recordLink = await page.locator('a[href*="/admin/maps/"][href$="/edit"]').first().getAttribute('href');
        await page.goto(new URL(recordLink, base).href);
        const edit = page.locator('[data-field=Location]');
        await edit.locator('.leaflet-container').waitFor();
        assert.equal(await edit.locator('[data-map-lat]').inputValue(), '-6.2');
        assert.equal(await edit.locator('[data-map-lng]').inputValue(), '106.8');
        await edit.locator('[data-map-lat]').fill('-7'); await edit.locator('[data-map-lat]').press('Tab');
        const update = page.waitForResponse(r => r.url().includes('/_live/update') && r.request().method() === 'POST');
        await page.getByRole('button', { name: 'Save changes', exact: true }).click();
        assert.equal((await update).status(), 200);
        await page.waitForURL(base + '/admin/maps');
        await page.goto(new URL(recordLink, base).href);
        await edit.locator('.leaflet-container').waitFor();
        assert.equal(await edit.locator('[data-map-lat]').inputValue(), '-7');
        assert.deepEqual(errors, []);
        console.log('Maps: Default/Noir/Sharp/Soft light and dark theme controls, Live create, preview, edit and persisted coordinates passed.');
    } finally { await browser.close(); }
})().catch(e => { console.error(e); process.exitCode = 1; });
