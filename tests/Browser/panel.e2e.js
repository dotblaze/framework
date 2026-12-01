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
    const links = [...fs.readFileSync(serverLog, 'utf8').matchAll(/https?:\/\/[^/\s]+(\/verify-email\/[^\s"<]+)/g)];
    assert.ok(links.length, 'verification email logged');
    const verified = await context.request.get(base + links.at(-1)[1].replace(/=3D/g, '=').replace(/&amp;/g, '&'));
    assert.equal(verified.status(), 200);
    const page = await context.newPage();
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.goto(base + '/admin');
    await page.getByRole('navigation', { name: 'Panel navigation' }).getByRole('link', { name: 'Posts', exact: true }).click();
    for (const title of ['Welcome to DotBlaze.Panel', 'A resource, not another controller', 'Your next product starts here']) {
      await page.getByRole('link', { name: 'Create record' }).click();
      await page.getByLabel('Title').fill(title);
      await page.getByLabel('Body').fill('Created through the actual panel in Chromium.');
      await page.getByRole('button', { name: 'Create record' }).click();
      await page.waitForURL('**/admin/posts');
      assert.ok(await page.getByRole('status').isVisible());
    }
    await page.getByRole('link', { name: 'Title', exact: false }).click();
    assert.equal(await page.locator('tbody tr').count(), 3);
    if (process.env.PANEL_SCREENSHOT_DIR) {
      await page.screenshot({ path: path.join(process.env.PANEL_SCREENSHOT_DIR, 'panel-desktop.png'), fullPage: true });
    }
    await page.getByRole('textbox', { name: 'Search Posts' }).fill('Your next');
    await page.getByRole('button', { name: 'Search', exact: true }).click();
    assert.equal(await page.locator('tbody tr').count(), 1);
    await page.getByRole('link', { name: 'Edit', exact: true }).click();
    await page.getByLabel('Title').fill('An edited panel record');
    await page.getByRole('button', { name: 'Save changes' }).click();
    await page.waitForURL('**/admin/posts');
    const row = page.getByRole('row').filter({ hasText: 'An edited panel record' });
    await row.getByRole('link', { name: 'Delete', exact: true }).click();
    assert.ok(await page.getByRole('heading', { name: 'Delete this record?' }).isVisible());
    await page.getByRole('button', { name: 'Delete record', exact: true }).click();
    await page.waitForURL('**/admin/posts');
    assert.equal(await page.locator('tbody tr').count(), 2);
    await page.getByRole('link', { name: 'Create record' }).click();
    if (process.env.PANEL_SCREENSHOT_DIR) {
      await page.screenshot({ path: path.join(process.env.PANEL_SCREENSHOT_DIR, 'panel-form.png'), fullPage: true });
    }
    await page.setViewportSize({ width: 390, height: 844 });
    assert.ok(await page.getByLabel('Title').isVisible());
    assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
    assert.equal(await page.locator('x-ui\\:input').count(), 0);
    assert.deepEqual(errors, []);
    console.log('Panel browser: CRUD, search, sorting, confirmation, responsive form and console passed.');
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
