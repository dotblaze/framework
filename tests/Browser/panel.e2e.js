// Run against SampleApp with mail:default=log and queue:default=sync, like live.e2e.js.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const base = process.env.BASE_URL ?? 'http://127.0.0.1:5077';
const serverLog = process.env.SERVER_LOG ?? 'server.log';

(async () => {
  const browser = await chromium.launch();
  try {
    const context = await browser.newContext({ viewport: { width: 1280, height: 850 } });
    const register = await context.request.get(base + '/register');
    const token = (await register.text()).match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
    const email = `panel-${Date.now()}@example.test`;
    const registered = await context.request.post(base + '/register', { form: {
      __RequestVerificationToken: token, Name: 'Panel demo', Email: email,
      Password: 'preview-password-123', PasswordConfirmation: 'preview-password-123'
    } });
    assert.equal(registered.status(), 200);
    const logBytes = fs.readFileSync(serverLog);
    const logText = logBytes.toString(logBytes[0] === 0xff && logBytes[1] === 0xfe ? 'utf16le' : 'utf8');
    const links = [...logText.matchAll(/https?:\/\/[^/\s]+(\/verify-email\/[^\s"<]+)/g)];
    assert.ok(links.length, 'verification email logged');
    const verified = await context.request.get(base + links.at(-1)[1].replace(/=3D/g, '=').replace(/&amp;/g, '&'));
    assert.equal(verified.status(), 200);
    const page = await context.newPage();
    const errors = [];
    const live = action => Promise.all([
      page.waitForResponse(response => response.url().includes('/_live/update') && response.request().method() === 'POST'),
      action()
    ]).then(async ([response]) => {
      assert.equal(response.status(), 200);
      await response.finished();
      await page.evaluate(() => Promise.all(window.Live.all().map(component => component.chain)));
    });
    page.on('pageerror', error => errors.push(error.message));
    await page.goto(base + '/admin');
    for (const width of [1280, 390]) {
      await page.setViewportSize({ width, height: 850 });
      assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), 'dashboard fits viewport');
      assert.ok(await page.locator('main .card').evaluateAll(cards => cards.length > 0 && cards.every(card => {
        const style = getComputedStyle(card);
        return parseFloat(style.paddingLeft) >= 20 && parseFloat(style.paddingRight) >= 20;
      })), 'dashboard cards have inner spacing');
    }
    await page.setViewportSize({ width: 1280, height: 850 });
    await page.getByRole('navigation', { name: 'Panel navigation' }).getByRole('link', { name: 'Posts', exact: true }).click();
    for (const title of ['Welcome to DotBlaze.Panel', 'A resource, not another controller', 'Your next product starts here']) {
      await page.getByRole('link', { name: 'Create record' }).click();
      await page.getByLabel('Title').fill(title);
      await page.getByLabel('Body').fill('Created through the actual panel in Chromium.');
      await page.getByRole('button', { name: 'Create record' }).click();
      await page.waitForURL('**/admin/posts');
      assert.ok(await page.getByRole('status').isVisible());
    }
    await live(() => page.getByRole('link', { name: 'Title', exact: false }).click());
    assert.equal(await page.locator('tbody tr').count(), 3);
    const trigger = page.locator('[data-open-search]');
    await trigger.focus();
    await page.keyboard.press('Control+k');
    const dialog = page.getByRole('dialog', { name: 'Global search' });
    const query = dialog.getByRole('searchbox');
    const delayed = '**/_search?term=resource';
    const pending = new Promise(resolve => page.route(delayed, resolve, { times: 1 }));
    await query.fill('resource');
    await page.waitForRequest(delayed, { timeout: 5000 });
    const slow = await pending;
    await query.fill('Welcome');
    const hit = dialog.getByRole('link', { name: 'Posts · Welcome to DotBlaze.Panel' });
    await hit.waitFor({ timeout: 5000 });
    const completed = page.waitForResponse(delayed);
    await slow.continue();
    await (await completed).finished();
    await page.evaluate(() => new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done))));
    assert.equal(await hit.count(), 1, 'a previous search must not replace newer results');
    await page.keyboard.press('ArrowDown');
    assert.ok(await hit.evaluate(node => node === document.activeElement));
    await page.keyboard.press('Escape');
    await page.waitForFunction(() => document.activeElement?.hasAttribute('data-open-search'));
    await page.setViewportSize({ width: 390, height: 850 });
    await trigger.click();
    await query.fill('unknown-record');
    await dialog.getByText('No matching records.').waitFor({ timeout: 5000 });
    assert.ok(await dialog.evaluate(node => node.scrollWidth <= node.clientWidth));
    await page.keyboard.press('Escape');
    await dialog.waitFor({ state: 'hidden', timeout: 2000 });
    await page.setViewportSize({ width: 1280, height: 850 });
    if (process.env.PANEL_SCREENSHOT_DIR) {
      await page.screenshot({ path: path.join(process.env.PANEL_SCREENSHOT_DIR, 'panel-desktop.png'), fullPage: true });
    }
    await page.getByRole('textbox', { name: 'Search Posts' }).fill('Your next');
    await live(() => page.getByRole('button', { name: 'Search', exact: true }).click());
    await page.waitForFunction(() => document.querySelectorAll('tbody tr').length === 1);
    assert.equal(await page.locator('tbody tr').count(), 1);
    await page.getByRole('link', { name: 'Edit', exact: true }).click();
    await page.getByLabel('Title').fill('An edited panel record');
    await page.getByRole('button', { name: 'Save changes' }).click();
    await page.waitForURL('**/admin/posts');
    const row = page.getByRole('row').filter({ hasText: 'An edited panel record' });
    await live(() => row.getByRole('link', { name: 'Delete', exact: true }).click());
    await page.getByRole('dialog').waitFor();
    assert.ok(await page.evaluate(() => document.querySelector('dialog').contains(document.activeElement)), 'focus enters modal');
    await live(() => page.keyboard.press('Escape'));
    await page.getByRole('dialog').waitFor({ state: 'detached' });
    await live(() => row.getByRole('link', { name: 'Delete', exact: true }).click());
    await live(() => page.getByRole('dialog').getByRole('button', { name: 'Confirm', exact: true }).click());
    await page.waitForFunction(() => document.querySelectorAll('tbody tr').length === 2);
    assert.equal(await page.locator('tbody tr').count(), 2);
    for (const checkbox of await page.getByRole('checkbox', { name: /^Select record/ }).all()) await checkbox.check();
    await live(() => page.getByRole('button', { name: 'Delete selected', exact: true }).click());
    await live(() => page.getByRole('dialog').getByRole('button', { name: 'Confirm', exact: true }).click());
    await page.getByText('No records found', { exact: true }).waitFor();
    await page.getByRole('link', { name: 'Create record' }).click();
    await page.getByLabel('Title').waitFor({ state: 'visible' });
    if (process.env.PANEL_SCREENSHOT_DIR) {
      await page.screenshot({ path: path.join(process.env.PANEL_SCREENSHOT_DIR, 'panel-form.png'), fullPage: true });
    }
    await page.setViewportSize({ width: 390, height: 844 });
    assert.ok(await page.getByLabel('Title').isVisible());
    assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
    assert.equal(await page.locator('x-ui\\:input').count(), 0);
    await page.setViewportSize({ width: 1280, height: 850 });
    await page.getByLabel('Title').fill('Advanced panel record');
    await page.getByLabel('Body').fill('Upload and repeater from Chromium.');
    await live(() => page.getByRole('button', { name: 'Add item', exact: true }).click());
    await page.getByLabel('Label', { exact: false }).fill('Docs');
    await page.getByLabel('Url', { exact: false }).fill('https://example.test/docs');
    await live(() => page.getByRole('button', { name: 'Clone item', exact: true }).click());
    assert.equal(await page.getByRole('button', { name: 'Remove item', exact: true }).count(), 2);
    await live(() => page.getByRole('button', { name: 'Remove item', exact: true }).last().click());
    await live(() => page.locator('input[type=file]').setInputFiles({ name: 'cover.png', mimeType: 'image/png',
      buffer: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=', 'base64') }));
    await page.getByRole('button', { name: 'Create record', exact: true }).click();
    await page.waitForURL('**/admin/posts');
    await page.getByRole('link', { name: 'Edit', exact: true }).click();
    assert.equal(await page.getByLabel('Label', { exact: false }).inputValue(), 'Docs');
    // FilePond lists the stored cover by its file name.
    const cover = page.locator('[data-fi-field="file-upload"]').first();
    assert.equal(JSON.parse(await cover.getAttribute('data-files')).length, 1);
    await cover.locator('.filepond--file-info-main', { hasText: /\.png$/ }).waitFor();
    await live(() => page.getByRole('button', { name: 'Create related record', exact: true }).click());
    await page.getByRole('dialog').getByLabel('Name').fill('Chromium tag');
    await live(() => page.getByRole('dialog').getByRole('button', { name: 'Confirm', exact: true }).click());
    await page.getByRole('cell', { name: 'Chromium tag', exact: true }).waitFor();
    await live(() => page.getByRole('button', { name: 'Detach', exact: true }).click());
    await live(() => page.getByRole('dialog').getByRole('button', { name: 'Confirm', exact: true }).click());
    await live(() => page.getByRole('button', { name: 'Attach record', exact: true }).click());
    await page.getByRole('dialog').getByLabel('Record', { exact: true }).selectOption({ label: 'Chromium tag' });
    await live(() => page.getByRole('dialog').getByRole('button', { name: 'Confirm', exact: true }).click());
    await page.getByRole('cell', { name: 'Chromium tag', exact: true }).waitFor();
    await page.goto(base + '/admin/posts');
    await live(() => page.getByRole('button', { name: 'Import', exact: true }).click());
    await live(() => page.getByRole('dialog').locator('input[type=file]').setInputFiles({ name: 'posts.csv', mimeType: 'text/csv', buffer: Buffer.from('Title,Body\nBrowser imported,Imported content\n') }));
    await live(() => page.getByRole('button', { name: 'Preview columns', exact: true }).click());
    await page.getByText('1 rows. Map the CSV headers to the fields below.').waitFor();
    await live(() => page.getByRole('dialog').getByRole('button', { name: 'Confirm', exact: true }).click());
    await page.getByText('Imported 1 rows; 0 failed.', { exact: true }).waitFor();
    await page.getByRole('cell', { name: 'Browser imported', exact: true }).waitFor();
    for (const format of ['csv', 'xlsx']) {
      await live(() => page.getByRole('button', { name: 'Export', exact: true }).click());
      await page.getByRole('dialog').getByLabel('Format').selectOption(format);
      const [download] = await Promise.all([page.waitForEvent('download'), live(() => page.getByRole('dialog').getByRole('button', { name: 'Confirm', exact: true }).click())]);
      assert.equal(download.suggestedFilename(), 'posts.' + format);
      const bytes = fs.readFileSync(await download.path());
      if (format === 'csv') assert.ok(bytes.toString('utf8').includes('Browser imported'));
      else assert.equal(bytes.subarray(0, 2).toString(), 'PK');
    }
    await page.goto(base + '/workspace');
    await page.getByRole('link', { name: 'Panel demo', exact: true }).click();
    const tenantRoot = new URL(page.url()).pathname;
    assert.match(tenantRoot, /^\/workspace\/\d+$/);
    await page.getByRole('navigation', { name: 'Panel navigation' }).getByRole('link', { name: 'Posts', exact: true }).click();
    assert.equal(new URL(page.url()).pathname, tenantRoot + '/posts');
    await page.getByRole('cell', { name: 'Browser imported', exact: true }).waitFor();
    assert.deepEqual(errors, []);
    console.log('Panel browser: CRUD, tables, modals, responsive forms, upload, repeater, relations, import, CSV/XLSX export and tenant/plugin navigation passed.');
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
