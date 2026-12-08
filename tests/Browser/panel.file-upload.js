const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const path = require('node:path');
(async () => {
    const browser = await chromium.launch();
    try {
        const page = await browser.newPage();
        const errors = []; page.on('pageerror', e => { errors.push(e.message); console.error(e.message); });
        let uploads = 0, fail = false;
        await page.route('http://upload.test/**', route => {
            if (route.request().url().endsWith('/_live/upload')) {
                uploads++;
                return route.fulfill({ status: fail ? 413 : 200, json: fail ? { message: 'Too big' } : { tokens: ['token-' + uploads] } });
            }
            return route.fulfill({ body: '<!doctype html><html><head><meta name="live-token" content="csrf"></head><body></body></html>', contentType: 'text/html' });
        });
        await page.goto('http://upload.test/');
        await page.evaluate(() => {
            window.mock = { snapshot: 'signed', checksum: 'checksum', values: {}, get(n) { return this.values[n]; }, set(n, v) { this.values[n] = v; }, loading() { return () => {}; } };
            window.Live = { find: () => mock, hook() {} };
            const owner = document.createElement('div'); owner.setAttribute('live:id', 'form');
            owner.innerHTML = '<form><div data-fi-field="file-upload" data-upload-path="Uploads.Cover" data-state-path="Data.Cover" data-files="[]"><input data-fi-state type="hidden"><div data-fi-pond-host><input data-fi-file-input type="file" name="Cover"><div class="fi-upload-actions"></div><p class="fi-upload-error"></p></div></div><button type="submit">Save</button></form>';
            owner.querySelector('[data-fi-field]').dataset.options = JSON.stringify({ allowMultiple: false, maxFiles: 1, maxParallelUploads: 2, allowRemove: true, allowImagePreview: true, allowImageExifOrientation: true, acceptedFileTypes: ['image/png'], maxFileSize: 1000000, imagePreviewHeight: '128', editor: true, editorMode: 1, editorRatios: [null, '1:1'], mimeTypeMap: {} });
            document.body.append(owner);
        });
        await page.addStyleTag({ path: path.resolve(__dirname, '../../src/DotBlaze.Panel/assets/panel.bundle.css') });
        await page.addScriptTag({ path: path.resolve(__dirname, '../../src/DotBlaze.Panel/assets/components.js') });
        await page.waitForSelector('.filepond--browser');
        const png = await page.evaluate(() => { const c = document.createElement('canvas'); c.width = 40; c.height = 20; c.getContext('2d').fillRect(0, 0, 40, 20); return c.toDataURL().split(',')[1]; });
        await page.setInputFiles('.filepond--browser', { name: 'test.png', mimeType: 'image/png', buffer: Buffer.from(png, 'base64') });
        await page.waitForFunction(() => mock.values['Uploads.Cover'] === 'token-1');
        await page.waitForFunction(() => { const p = document.querySelector('.filepond--root'), b = document.querySelector('.fi-upload-actions button'); return p && b && p.getBoundingClientRect().bottom <= b.getBoundingClientRect().top; });
        await page.getByRole('button', { name: 'Edit test.png', exact: true }).click();
        await page.getByRole('combobox', { name: 'Crop aspect ratio' }).selectOption('1:1');
        await page.getByRole('button', { name: 'Rotate right', exact: true }).click();
        await page.getByRole('button', { name: 'Apply', exact: true }).click();
        await page.waitForFunction(() => mock.values['Uploads.Cover'] === 'token-2');
        await page.waitForFunction(() => document.querySelectorAll('.filepond--item').length === 1, null, { timeout: 5000 }).catch(async e => { console.log(await page.locator('body').innerText()); throw e; });
        assert.equal(await page.locator('dialog').count(), 0);
        await page.waitForFunction(() => { const p = document.querySelector('.filepond--root'), b = document.querySelector('.fi-upload-actions button'); return p && b && p.getBoundingClientRect().bottom <= b.getBoundingClientRect().top; });
        await page.getByRole('button', { name: 'Edit test.png', exact: true }).click();
        await page.getByRole('button', { name: 'Cancel', exact: true }).click();
        assert.equal(uploads, 2);
        await page.locator('.filepond--action-revert-item-processing').click();
        await page.waitForFunction(() => mock.values['Uploads.Cover'] === null);
        fail = true;
        await page.setInputFiles('.filepond--browser', { name: 'fail.png', mimeType: 'image/png', buffer: Buffer.from(png, 'base64') });
        await page.waitForSelector('[data-filepond-item-state="processing-error"]');
        assert.equal(await page.evaluate(() => mock.values['Uploads.Cover']), null);
        fail = false;
        await page.locator('.filepond--action-retry-item-processing').click();
        await page.waitForFunction(() => mock.values['Uploads.Cover'] === 'token-4');
        await page.evaluate(() => {
            const root = document.querySelector('[data-fi-field]');
            root._fi.destroy(); root.remove();
            const multiple = document.createElement('div');
            multiple.dataset.fiField = 'file-upload'; multiple.dataset.files = '[]';
            multiple.dataset.statePath = 'Data.Files'; multiple.dataset.uploadPath = 'MultipleUploads.Files';
            multiple.dataset.options = JSON.stringify({ allowMultiple: true, maxFiles: 3, maxParallelUploads: 2, allowRemove: true, allowReorder: true, acceptedFileTypes: ['image/png'], maxFileSize: 1000000, imagePreviewHeight: '128', mimeTypeMap: {} });
            multiple.innerHTML = '<input data-fi-state type="hidden"><div data-fi-pond-host><input data-fi-file-input type="file" multiple name="Files"><div class="fi-upload-actions"></div><p class="fi-upload-error"></p></div>';
            document.querySelector('form').prepend(multiple);
        });
        await page.waitForSelector('.filepond--browser[multiple]');
        await page.setInputFiles('.filepond--browser', ['a', 'b'].map(name => ({ name: name + '.png', mimeType: 'image/png', buffer: Buffer.from(png, 'base64') })));
        await page.waitForFunction(() => mock.values['MultipleUploads.Files']?.length === 2);
        assert.equal(new Set(await page.evaluate(() => mock.values['MultipleUploads.Files'])).size, 2);
        await page.locator('.filepond--action-revert-item-processing').first().click();
        await page.waitForFunction(() => mock.values['MultipleUploads.Files']?.length === 1);
        assert.deepEqual(errors, []);
        console.log('FilePond: signed upload, crop/rotate/apply, cancel, remove, failure/retry and parallel multiple uploads passed.');
    } finally { await browser.close(); }
})().catch(e => { console.error(e); process.exitCode = 1; });
