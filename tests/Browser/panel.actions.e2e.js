// Panel actions in Chromium: action groups, slide-over and form modals, replicate, bulk selection, modal CRUD,
// soft deletes (restore / force delete) and grouped bulk actions. Run like panel.e2e.js (queue sync, mail log).
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const base = process.env.BASE_URL ?? 'http://127.0.0.1:5077';
const serverLog = process.env.SERVER_LOG ?? 'server.log';
const shots = process.env.PANEL_SCREENSHOT_DIR;

(async () => {
  const browser = await chromium.launch();
  try {
    const context = await browser.newContext({ viewport: { width: 1280, height: 850 } });
    const register = await context.request.get(base + '/register');
    const token = (await register.text()).match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
    const email = `actions-${Date.now()}@example.test`;
    const registered = await context.request.post(base + '/register', { form: {
      __RequestVerificationToken: token, Name: 'Actions demo', Email: email,
      Password: 'preview-password-123', PasswordConfirmation: 'preview-password-123'
    } });
    assert.equal(registered.status(), 200);
    const logBytes = fs.readFileSync(serverLog);
    const logText = logBytes.toString(logBytes[0] === 0xff && logBytes[1] === 0xfe ? 'utf16le' : 'utf8');
    const links = [...logText.matchAll(/https?:\/\/[^/\s]+(\/verify-email\/[^\s"<]+)/g)];
    assert.ok(links.length, 'verification email logged');
    assert.equal((await context.request.get(base + links.at(-1)[1].replace(/=3D/g, '=').replace(/&amp;/g, '&'))).status(), 200);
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
    const shot = async name => { if (shots) { await page.waitForTimeout(400); await page.screenshot({ path: path.join(shots, name + '.png') }); } };
    const dialog = () => page.getByRole('dialog');

    // Posts: an action group per row, a custom slide-over action and replicate.
    await page.goto(base + '/admin/posts');
    for (const title of ['First action post', 'Second action post']) {
      await page.getByRole('link', { name: 'Create record' }).click();
      await page.getByLabel('Title').fill(title);
      await page.getByLabel('Body').fill('Body of ' + title);
      await page.getByRole('button', { name: 'Create record' }).click();
      await page.waitForURL('**/admin/posts');
    }
    const row = page.getByRole('row').filter({ hasText: 'First action post' });
    await row.getByRole('button', { name: 'Actions', exact: true }).click();
    const menu = page.getByRole('menu');
    await menu.waitFor();
    assert.equal(await row.getByRole('button', { name: 'Actions', exact: true }).getAttribute('aria-expanded'), 'true');
    assert.ok(await menu.getByRole('menuitem', { name: 'Replicate' }).isVisible());
    await shot('actions-dropdown');
    await page.keyboard.press('Escape');
    await menu.waitFor({ state: 'hidden' });

    await row.getByRole('button', { name: 'Actions', exact: true }).click();
    await live(() => menu.getByRole('menuitem', { name: 'Change title' }).click());
    await dialog().waitFor();
    assert.ok(await page.locator('dialog.fi-modal-slide-over').isVisible(), 'slide-over');
    assert.equal(await dialog().getByLabel('New title').inputValue(), 'First action post');
    await shot('actions-slide-over');
    await dialog().getByLabel('New title').fill('Renamed action post');
    await live(() => dialog().getByRole('button', { name: 'Confirm', exact: true }).click());
    await page.getByRole('cell', { name: 'Renamed action post', exact: true }).waitFor();
    await page.getByText('Title changed').first().waitFor();

    const renamed = page.getByRole('row').filter({ hasText: 'Renamed action post' });
    await renamed.getByRole('button', { name: 'Actions', exact: true }).click();
    await live(() => page.getByRole('menu').getByRole('menuitem', { name: 'Replicate' }).click());
    assert.equal(await dialog().getByLabel('Title of the copy').inputValue(), 'Renamed action post (copy)');
    await shot('actions-replicate');
    await Promise.all([page.waitForURL(/\/admin\/posts\/\d+\/edit$/), dialog().getByRole('button', { name: 'Confirm', exact: true }).click()]);
    assert.equal(await page.getByLabel('Title').inputValue(), 'Renamed action post (copy)');
    assert.ok(await page.getByRole('link', { name: 'View', exact: true }).isVisible(), 'view header action on the edit page');
    await shot('actions-edit-header');

    // Confirmation modal: Esc and click-away close it.
    await page.goto(base + '/admin/posts');
    const second = page.getByRole('row').filter({ hasText: 'Second action post' });
    await live(() => second.getByRole('link', { name: 'Delete', exact: true }).click());
    await dialog().waitFor();
    assert.equal(await dialog().getByRole('heading').innerText(), 'Delete post');
    await shot('actions-confirm');
    await live(() => page.mouse.click(10, 10));
    await dialog().waitFor({ state: 'detached' });

    // Bulk selection toolbar.
    const bulk = page.locator('[data-fi-bulk]');
    assert.ok(await bulk.isHidden());
    await second.getByRole('checkbox').check();
    await bulk.getByText('1 record selected').waitFor();
    await bulk.getByRole('button', { name: 'Select all', exact: true }).click();
    assert.equal(await bulk.locator('[data-fi-bulk-count]').innerText(), String(await page.getByRole('checkbox', { name: /^Select record/ }).count()));
    await shot('actions-bulk');
    await live(() => bulk.getByRole('button', { name: 'Export selected', exact: true }).click());
    const [download] = await Promise.all([page.waitForEvent('download'), live(() => dialog().getByRole('button', { name: 'Confirm', exact: true }).click())]);
    assert.ok(fs.readFileSync(await download.path()).toString('utf8').includes('Second action post'));

    // Showcase: modal create / view / edit (slide-over), soft deletes and grouped bulk actions.
    await page.goto(base + '/admin/showcase-tasks');
    await live(() => page.getByRole('button', { name: 'New task' }).click());
    await dialog().getByLabel('Title').fill('Write the docs');
    await shot('actions-create-modal');
    await live(() => dialog().getByRole('button', { name: 'Create & create another' }).click());
    assert.equal(await dialog().getByLabel('Title').inputValue(), '');
    await dialog().getByLabel('Title').fill('Ship the release');
    await live(() => dialog().getByRole('button', { name: 'Create', exact: true }).click());
    await dialog().waitFor({ state: 'detached' });
    await page.getByRole('cell', { name: 'Ship the release', exact: true }).waitFor();
    await page.getByRole('cell', { name: 'Write the docs', exact: true }).waitFor();

    const task = page.getByRole('row').filter({ hasText: 'Write the docs' });
    await live(() => task.getByRole('button', { name: 'View', exact: true }).click());
    await dialog().getByText('Write the docs').first().waitFor();
    await shot('actions-view-modal');
    await live(() => dialog().getByRole('button', { name: 'Close', exact: true }).last().click());
    await live(() => task.getByRole('button', { name: 'Edit', exact: true }).click());
    await dialog().getByLabel('Title').fill('Write the action docs');
    await live(() => dialog().getByRole('button', { name: 'Save changes', exact: true }).click());
    await page.getByRole('cell', { name: 'Write the action docs', exact: true }).waitFor();

    const openFilters = async () => { if (!await page.locator('details.fi-ta-filters-dropdown[open]').count()) await page.locator('summary[aria-label="Filter"]').click(); };
    const docs = page.getByRole('row').filter({ hasText: 'Write the action docs' });
    await docs.getByRole('button', { name: 'Actions', exact: true }).click();
    assert.equal(await page.getByRole('menu').getByRole('menuitem', { name: 'Restore' }).count(), 0, 'restore only on trashed records');
    await live(() => page.getByRole('menu').getByRole('menuitem', { name: 'Delete' }).click());
    await live(() => dialog().getByRole('button', { name: 'Confirm', exact: true }).click());
    await page.getByRole('cell', { name: 'Write the action docs', exact: true }).waitFor({ state: 'detached' });
    await openFilters(); await live(() => page.locator('.fi-ta-filters').getByLabel('Trashed records').selectOption('only'));
    await page.locator('summary[aria-label="Filter"]').click();
    const trashed = page.getByRole('row').filter({ hasText: 'Write the action docs' });
    await trashed.getByRole('button', { name: 'Actions', exact: true }).click();
    await live(() => page.getByRole('menu').getByRole('menuitem', { name: 'Restore' }).click());
    await live(() => dialog().getByRole('button', { name: 'Confirm', exact: true }).click());
    await page.getByText('No records found', { exact: true }).waitFor();
    await openFilters(); await live(() => page.locator('.fi-ta-filters').getByLabel('Trashed records').selectOption(''));

    for (const checkbox of await page.getByRole('checkbox', { name: /^Select record/ }).all()) await checkbox.check();
    await page.getByRole('button', { name: 'Bulk actions' }).click();
    await shot('actions-bulk-group');
    await live(() => page.getByRole('menu').getByRole('menuitem', { name: 'Mark as done' }).click());
    await live(() => dialog().getByRole('button', { name: 'Confirm', exact: true }).click());
    await page.getByText('Marked as done').first().waitFor();
    assert.equal(await page.getByRole('cell', { name: 'done', exact: true }).count(), 2);

    await page.setViewportSize({ width: 390, height: 844 });
    assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), 'no horizontal overflow');
    assert.deepEqual(errors, []);
    console.log('Panel actions browser: groups, slide-over, replicate, bulk selection, modal CRUD, soft deletes and bulk groups passed.');
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
