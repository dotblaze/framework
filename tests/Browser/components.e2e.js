// Run against an isolated migrated SampleApp database; creates its own verified user and records.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const base = process.env.BASE_URL || 'http://localhost:5081';
const serverLog = process.env.SERVER_LOG || 'server.log';

(async () => {
  const browser = await chromium.launch();
  try {
    const context = await browser.newContext({ viewport: { width: 1280, height: 900 } });
    const registration = await context.request.get(base + '/register');
    const token = (await registration.text()).match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
    const email = `components-${Date.now()}@example.test`;
    await context.request.post(base + '/register', { form: { __RequestVerificationToken: token, Name: 'Components tester', Email: email, Password: 'example-password-123', PasswordConfirmation: 'example-password-123' } });
    const log = fs.readFileSync(serverLog, 'utf8');
    const links = [...log.matchAll(/https?:\/\/[^/\s]+(\/verify-email\/[^\s"<]+)/g)];
    assert.ok(links.length, 'verification mail logged');
    await context.request.get(base + links.at(-1)[1].replace(/=3D/g, '=').replace(/&amp;/g, '&'));
    const page = await context.newPage();
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.goto(base + '/components');
    await page.getByRole('heading', { name: 'Standalone components', level: 1 }).waitFor();
    const root = page.locator('.db-components').first();
    const settle = () => page.evaluate(() => Promise.all(window.Live.all().map(c => c.chain)));
    // Host page styles stay unchanged by the scoped component CSS.
    const outside = await page.locator('main').evaluate(el => ({ display: getComputedStyle(el).display, max: getComputedStyle(el).maxWidth }));
    assert.notEqual(outside.display, 'flex');
    await root.getByRole('textbox', { name: /^Title/ }).fill('Browser standalone post');
    await root.getByRole('textbox', { name: /^Body/ }).fill('A browser-created post body.');
    await root.getByRole('button', { name: 'Save post' }).click();
    await root.getByRole('status').filter({ hasText: 'Post created.' }).waitFor();
    await root.getByText('Browser standalone post', { exact: true }).waitFor();
    await root.getByLabel('Note', { exact: true }).fill('Clear this');
    await root.getByRole('button', { name: 'Clear note' }).click();
    await page.getByRole('dialog').waitFor();
    await page.getByRole('dialog').getByRole('button', { name: 'Cancel' }).click();
    await page.getByRole('dialog').waitFor({ state: 'detached' });
    assert.equal(await root.getByLabel('Note', { exact: true }).inputValue(), 'Clear this');
    await root.getByRole('button', { name: 'Clear note' }).click();
    await page.getByRole('dialog').getByRole('button', { name: 'Confirm', exact: true }).click();
    await page.getByRole('dialog').waitFor({ state: 'detached' });
    assert.equal(await root.getByLabel('Note', { exact: true }).inputValue(), '');
    await root.getByRole('button', { name: 'Rename', exact: true }).click();
    await page.getByRole('dialog').getByRole('textbox', { name: /^Title/ }).fill('Renamed in browser');
    await page.getByRole('dialog').getByRole('button', { name: 'Confirm', exact: true }).click();
    await root.getByText('Renamed in browser', { exact: true }).waitFor();
    await root.getByRole('searchbox').fill('no-such-title');
    await root.getByText('No records found', { exact: true }).waitFor();
    await root.getByRole('searchbox').fill('');
    await root.getByText('Renamed in browser', { exact: true }).waitFor();
    await root.getByLabel('Filter Posts created').selectOption('month');
    await settle();
    await page.waitForFunction(() => [...document.querySelectorAll('[data-fi-chart]')].some(el => JSON.parse(el.textContent).data.labels.length === 30));
    const notes = page.locator('.db-components').filter({ has: page.getByRole('heading', { name: 'Independent notes component' }) });
    await notes.first().getByRole('button', { name: /Add/ }).click();
    await notes.first().getByRole('textbox', { name: /^Text/ }).fill('Nested note');
    await notes.first().getByRole('button', { name: 'Validate notes' }).click();
    await notes.first().getByRole('status').waitFor();
    await notes.last().scrollIntoViewIfNeeded();
    await settle();
    assert.equal(await notes.count(), 2);
    assert.equal(await notes.last().getByRole('textbox', { name: /^Text/ }).count(), 0);
    assert.deepEqual(errors, []);
    console.log('Standalone components: form save, isolated layout/state, action cancel/confirm/rename, search, chart filter and repeater passed.');
  } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
