const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const base = process.env.BASE_URL || 'http://localhost:5080';
(async () => {
    // Full Chromium includes the native PDF viewer; headless shell cannot prove PDF rendering.
    const browser = await chromium.launch({ channel: 'chromium' });
    try {
        const context = await browser.newContext({ viewport: { width: 1440, height: 1000 } });
        const register = await context.request.get(base + '/register');
        const token = (await register.text()).match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
        await context.request.post(base + '/register', { form: { __RequestVerificationToken: token, Name: 'Media test', Email: `media-${Date.now()}@example.test`, Password: 'media-test-password-123', PasswordConfirmation: 'media-test-password-123' } });
        const bytes = fs.readFileSync(process.env.SERVER_LOG);
        const log = bytes.toString(bytes[0] === 0xff && bytes[1] === 0xfe ? 'utf16le' : 'utf8');
        const links = [...log.matchAll(/https?:\/\/[^/\s]+(\/verify-email\/[^\s"<]+)/g)];
        assert.ok(links.length);
        await context.request.get(base + links.at(-1)[1].replace(/=3D/g, '=').replace(/&amp;/g, '&'));
        const page = await context.newPage(), errors = [];
        page.on('pageerror', error => errors.push(error.message));
        await page.goto(base + '/admin/media-gallery');
        assert.equal(await page.locator('[data-db-media]').count(), 2);
        assert.equal(await page.locator('[data-media-item]').count(), 14);
        const gallery = page.locator('[data-db-media]').first();
        const card = gallery.locator('[data-media-item]').first();
        const assertFillsPreview = async selector => {
            const dimensions = await page.locator('.db-media-body ' + selector).evaluate(el => {
                const media = el.getBoundingClientRect(), host = el.parentElement.getBoundingClientRect();
                return { width: media.width, height: media.height, hostWidth: host.width, hostHeight: host.height, fit: getComputedStyle(el).objectFit };
            });
            assert.ok(Math.abs(dimensions.width - dimensions.hostWidth) < 2, selector + ' fills preview width');
            assert.ok(Math.abs(dimensions.height - dimensions.hostHeight) < 2, selector + ' fills preview height');
            assert.equal(dimensions.fit, 'contain', 'Preserve aspect ratio without cropping');
        };
        await card.click();
        const dialog = page.locator('dialog.db-media-dialog');
        await dialog.waitFor();
        for (const label of ['Previous', 'Next', 'Zoom in', 'Open file', 'Download', 'Close']) {
            const control = dialog.locator(`[aria-label="${label}"]`);
            assert.equal(await control.textContent(), '');
            assert.equal(await control.getAttribute('title'), label);
            assert.equal(await control.locator('svg[aria-hidden="true"]').count(), 1);
        }
        assert.equal(await dialog.getByRole('button', { name: 'Previous', exact: true }).isDisabled(), true);
        await page.waitForFunction(() => document.querySelector('.db-media-body img')?.naturalWidth > 0);
        await assertFillsPreview('img');
        assert.equal(await dialog.getByRole('button', { name: 'Close', exact: true }).evaluate(el => el === document.activeElement), true);
        await page.keyboard.press('Tab');
        assert.equal(await page.evaluate(() => !!document.activeElement.closest('dialog')), true);
        await dialog.getByRole('button', { name: 'Zoom in', exact: true }).click();
        assert.equal(await page.locator('.db-media-body').evaluate(el => el.scrollWidth > el.clientWidth || el.scrollHeight > el.clientHeight), true);
        const body = await page.locator('.db-media-body').boundingBox();
        await page.mouse.move(body.x + 200, body.y + 200); await page.mouse.down();
        await page.mouse.move(body.x + 100, body.y + 100, { steps: 5 }); await page.mouse.up();
        assert.equal(await page.locator('.db-media-body').evaluate(el => el.scrollLeft > 0 || el.scrollTop > 0), true);
        assert.equal(await dialog.getByRole('button', { name: 'Reset zoom', exact: true }).locator('svg').count(), 1);
        await dialog.getByRole('button', { name: 'Reset zoom', exact: true }).click();
        await assertFillsPreview('img');
        await page.keyboard.press('ArrowRight');
        await dialog.getByRole('heading', { name: 'Pattern.png', exact: true }).waitFor();
        await page.keyboard.press('Escape'); await dialog.waitFor({ state: 'detached' });
        assert.equal(await card.evaluate(el => el === document.activeElement), true);
        for (const [file, selector] of [['Clip.mp4', 'video'], ['Tone.wav', 'audio']]) {
            await gallery.getByRole('link', { name: `View ${file}`, exact: true }).click();
            await page.waitForFunction(selector => document.querySelector('.db-media-body ' + selector)?.readyState >= 1, selector);
            if (selector === 'video') await assertFillsPreview('video');
            await page.evaluate(selector => { window.testPlayer = document.querySelector('.db-media-body ' + selector); return window.testPlayer.play(); }, selector);
            await dialog.getByRole('button', { name: 'Next', exact: true }).click();
            assert.equal(await page.evaluate(() => window.testPlayer.paused && !window.testPlayer.hasAttribute('src')), true);
            await page.keyboard.press('Escape');
        }
        await gallery.getByRole('link', { name: 'View Guide.pdf', exact: true }).click();
        await dialog.locator('iframe').waitFor();
        assert.match(await dialog.locator('iframe').getAttribute('src'), /^blob:/);
        await dialog.getByText('PDF not displayed? Use Open file or Download.').waitFor();
        const pdfUrl = await dialog.locator('iframe').getAttribute('src');
        const nativeViewer = page.frames().find(frame => frame.url().startsWith('chrome-extension://'))
            ?? await page.waitForEvent('framenavigated', { predicate: frame => frame.url().startsWith('chrome-extension://') });
        await nativeViewer.waitForFunction(() => {
            const viewer = document.querySelector('pdf-viewer');
            return viewer?.loadState_ === 'success' && viewer.documentDimensions?.pageDimensions?.length === 1;
        });
        assert.equal(page.frames().some(frame => frame.url() === 'chrome-error://chromewebdata/'), false);
        assert.equal(await dialog.locator('iframe').getAttribute('sandbox'), null);
        await dialog.getByRole('button', { name: 'Close', exact: true }).click();
        await page.waitForFunction(url => ![...document.querySelectorAll('iframe')].some(frame => frame.src === url), pdfUrl);
        assert.equal(await page.evaluate(async url => { try { await fetch(url); return false; } catch { return true; } }, pdfUrl), true, 'PDF blob is revoked on close');
        await gallery.getByRole('link', { name: 'View Readme.txt', exact: true }).click();
        await dialog.locator('pre').filter({ hasText: '<img src=x onerror=alert(1)>' }).waitFor();
        assert.equal(await dialog.locator('pre img').count(), 0);
        await page.keyboard.press('Escape');
        await gallery.getByRole('link', { name: 'View Archive.zip', exact: true }).click();
        await dialog.getByText('No preview for this file type. Use Open file or Download.').waitFor();
        assert.equal(await dialog.getByRole('button', { name: 'Next', exact: true }).isDisabled(), true);
        const download = page.waitForEvent('download'); await dialog.getByRole('link', { name: 'Download', exact: true }).click();
        assert.equal((await download).suggestedFilename(), 'archive.zip');
        await page.keyboard.press('Escape');
        // MIME mismatch, transport failure, and bounded response readers all fail closed.
        for (const response of [
            { status: 503, body: 'Unavailable' },
            { contentType: 'text/html', body: '<script>window.unsafe=true</script>' },
            { contentType: 'text/plain', body: 'x'.repeat(256 * 1024 + 1) }
        ]) {
            await page.route('**/media-samples/readme.txt', route => route.fulfill(response), { times: 1 });
            await gallery.getByRole('link', { name: 'View Readme.txt', exact: true }).click();
            await dialog.getByText('Preview unavailable. Use Open file or Download.').waitFor();
            assert.equal(await dialog.locator('pre').count(), 0);
            await page.keyboard.press('Escape');
        }
        await page.route('**/media-samples/guide.pdf', route => route.fulfill({ contentType: 'application/pdf', body: '<html>Not a PDF</html>' }), { times: 1 });
        await gallery.getByRole('link', { name: 'View Guide.pdf', exact: true }).click();
        await dialog.getByText('Preview unavailable. Use Open file or Download.').waitFor();
        assert.equal(await dialog.locator('iframe').count(), 0);
        await page.keyboard.press('Escape');
        await card.click();
        await page.addStyleTag({ content: '*, *::before, *::after { transition: none !important; }' });
        for (const theme of ['default', 'noir', 'sharp', 'soft']) for (const dark of [false, true]) {
            const actual = await page.evaluate(({ theme, dark }) => {
                document.documentElement.dataset.fiPanelTheme = theme;
                document.documentElement.classList.toggle('dark', dark);
                const viewer = getComputedStyle(document.querySelector('.db-media-dialog'));
                const section = getComputedStyle(document.querySelector('.fi-wi-media'));
                const control = getComputedStyle(document.querySelector('.db-media-dialog .fi-btn'));
                const probe = document.createElement('button'); probe.className = 'fi-btn'; document.body.append(probe);
                const reference = getComputedStyle(probe);
                const result = { surface: viewer.backgroundColor, expectedSurface: section.backgroundColor, radius: viewer.borderRadius, expectedRadius: section.borderRadius, button: control.backgroundColor, expectedButton: reference.backgroundColor };
                probe.remove(); return result;
            }, { theme, dark });
            assert.equal(actual.surface, actual.expectedSurface, `${theme}/${dark}: surface`);
            assert.equal(actual.radius, actual.expectedRadius, `${theme}/${dark}: radius`);
            assert.equal(actual.button, actual.expectedButton, `${theme}/${dark}: button`);
        }
        if (process.env.MEDIA_SCREENSHOT) await page.screenshot({ path: process.env.MEDIA_SCREENSHOT });
        await page.setViewportSize({ width: 390, height: 844 });
        assert.equal(await dialog.evaluate(el => el.getBoundingClientRect().width <= innerWidth), true);
        await page.keyboard.press('Escape');
        await page.setViewportSize({ width: 1440, height: 1000 });
        // Live-like removal tears down the viewer and player, including when a morph removes only the dialog.
        await gallery.getByRole('link', { name: 'View Clip.mp4', exact: true }).click();
        await page.evaluate(() => { window.testPlayer = document.querySelector('.db-media-body video'); document.querySelector('.db-media-dialog').remove(); });
        await page.waitForFunction(() => window.testPlayer.paused && !window.testPlayer.hasAttribute('src'));
        await page.goto(base + '/components');
        await page.locator('.fi-wi-media [data-media-item]').first().click();
        await page.locator('.db-media-dialog img').waitFor();
        await page.keyboard.press('Escape');
        await page.locator('.fi-in-entry-media [data-media-item]').first().click();
        await page.locator('.db-media-dialog img').waitFor();
        assert.equal(await page.locator('.db-media-dialog').evaluate(el => el.closest('.db-components') !== null), true);
        await page.keyboard.press('Escape');
        assert.deepEqual(errors, []);
        console.log('Media: Panel and standalone, keyboard/focus, zoom/pan, real video/audio playback and cleanup, PDF/text, download, failure limits, four light/dark themes and mobile passed.');
    } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
