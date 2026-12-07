// Panel tables in Chromium: empty state, inline editing, filters, query builder, column manager, grouping, page size.
// Run against SampleApp with mail:default=log and queue:default=sync, like panel.e2e.js.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const base = process.env.BASE_URL ?? 'http://127.0.0.1:5077';
const serverLog = process.env.SERVER_LOG ?? 'server.log';

(async () => {
  const browser = await chromium.launch();
  try {
    const context = await browser.newContext({ viewport: { width: 1280, height: 900 } });
    const register = await context.request.get(base + '/register');
    const token = (await register.text()).match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
    const email = `tables-${Date.now()}@example.test`;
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
    page.on('pageerror', error => errors.push(error.message));
    const live = action => Promise.all([
      page.waitForResponse(response => response.url().includes('/_live/update') && response.request().method() === 'POST'),
      action()
    ]).then(async ([response]) => {
      assert.equal(response.status(), 200);
      await response.finished();
      await page.evaluate(() => Promise.all(window.Live.all().map(component => component.chain)));
    });
    const overview = () => page.locator('.fi-ta-pagination-overview').innerText();

    // Empty state with an action that seeds the demo catalog.
    await page.goto(base + '/admin');
    await page.getByRole('navigation', { name: 'Panel navigation' }).getByRole('link', { name: 'Products', exact: true }).click();
    await page.getByRole('heading', { name: 'No products yet' }).waitFor();
    await live(() => page.getByRole('button', { name: 'Seed demo products' }).click());
    assert.match(await overview(), /Showing 1 to 10 of 24 results/);

    // Inline editing: text input, toggle and select columns save immediately.
    const row = () => page.getByRole('row').filter({ hasText: 'Aurora Headphones' });
    const stock = row().locator('input[data-column="Stock"]');
    await stock.fill('42');
    await live(() => stock.press('Enter'));
    await live(() => row().getByRole('switch').click());
    await live(() => row().locator('select[data-column="Status"]').selectOption('archived'));
    await page.reload();
    assert.equal(await row().locator('input[data-column="Stock"]').inputValue(), '42');
    assert.equal(await row().getByRole('switch').isChecked(), false);
    assert.equal(await row().locator('select[data-column="Status"]').inputValue(), 'archived');

    // Filters dropdown: a select filter, its indicator and the active-count badge.
    await page.locator('summary[aria-label="Filter"]').click();
    await live(() => page.locator('.fi-ta-filters').getByLabel('Status', { exact: true }).selectOption('draft'));
    assert.match(await overview(), /of 5 results/);
    await page.locator('.fi-ta-filter-indicators').getByText('Status: Draft').waitFor();
    assert.equal(await page.locator('summary[aria-label="Filter"] .fi-badge-count').innerText(), '1');
    await live(() => page.locator('.fi-ta-filter-indicators').getByRole('button', { name: 'Remove filter: Status: Draft' }).click());
    assert.match(await overview(), /of 24 results/);

    // Query builder: Price >= 1000.
    if (!await page.locator('details.fi-ta-filters-dropdown[open]').count())
      await page.locator('summary[aria-label="Filter"]').click();
    await page.locator('.fi-ta-qb').getByText('Add rule', { exact: true }).first().click();
    await live(() => page.locator('.fi-ta-qb').getByRole('menuitem', { name: 'Price' }).click());
    await live(() => page.locator('.fi-ta-qb').getByLabel('Price operator').selectOption('gte'));
    const value = page.locator('.fi-ta-qb').getByLabel('Price value');
    await value.fill('1000');
    await live(() => value.press('Tab'));
    assert.match(await overview(), /of 2 results/);
    await live(() => page.locator('.fi-ta-qb').getByRole('button', { name: 'Remove rule' }).click());
    assert.match(await overview(), /of 24 results/);
    await page.keyboard.press('Escape');

    // Column manager hides a column.
    assert.ok(await page.getByRole('columnheader', { name: 'Tags', exact: true }).count());
    await page.locator('summary[aria-label="Toggle columns"]').click();
    await live(() => page.getByRole('checkbox', { name: 'Tags', exact: true }).uncheck());
    assert.equal(await page.getByRole('columnheader', { name: 'Tags', exact: true }).count(), 0);
    await page.keyboard.press('Escape');

    // Grouping with subtotals, then the page size.
    await live(() => page.getByLabel('Group by').selectOption('Category'));
    await page.getByText('Category: Audio').waitFor();
    assert.ok(await page.getByText('Subtotal').count());
    await live(() => page.getByLabel('Group by').selectOption({ label: 'Group by' }));
    await live(() => page.locator('.fi-ta-per-page select').selectOption('25'));
    assert.match(await overview(), /Showing 1 to 24 of 24 results/);
    assert.ok(page.url().includes('perPage=25'), 'page size kept in the URL');

    // Content layout grid and custom data tables render.
    await page.getByRole('navigation', { name: 'Panel navigation' }).getByRole('link', { name: 'Product gallery', exact: true }).click();
    await page.locator('.fi-ta-record').first().waitFor();
    await page.getByRole('navigation', { name: 'Panel navigation' }).getByRole('link', { name: 'Supplier catalog', exact: true }).click();
    await page.getByRole('cell', { name: 'SUP-001' }).waitFor();

    // No horizontal page overflow on a phone; the table scrolls inside its container.
    await page.goto(base + '/admin/products');
    await page.setViewportSize({ width: 390, height: 850 });
    assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), 'products page fits a phone');

    assert.deepEqual(errors, []);
    console.log('Panel tables browser: all checks passed.');
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exit(1); });
