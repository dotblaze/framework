// Schemas & infolists in Chromium: tabs (ARIA, keyboard, query string), collapsible sections, the wizard
// (server-validated Next, Back, submit on the last step) and the view page's entries.
// Run against SampleApp like panel.e2e.js (mail:default=log, queue:default=sync). PANEL_SCREENSHOT_DIR saves screenshots.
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
    const context = await browser.newContext({ viewport: { width: 1280, height: 900 } });
    const register = await context.request.get(base + '/register');
    const token = (await register.text()).match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
    const email = `schemas-${Date.now()}@example.test`;
    const registered = await context.request.post(base + '/register', { form: {
      __RequestVerificationToken: token, Name: 'Schemas demo', Email: email,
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
    const shot = async name => { if (shots) await page.screenshot({ path: path.join(shots, name), fullPage: true }); };

    // Layouts in a create form: tabs keep their state across live updates.
    await page.goto(base + '/admin/schema-demos/create');
    await page.getByLabel('Name').fill('Showcase record');
    await page.getByLabel('Email').fill('showcase@example.test');
    const tabs = page.getByRole('tablist', { name: 'Options' });
    assert.equal(await tabs.getByRole('tab').count(), 3);
    assert.equal(await tabs.getByRole('tab', { name: /Pricing/ }).getAttribute('aria-selected'), 'true');
    assert.ok(await page.getByLabel('Price').isVisible());
    assert.ok(!(await page.getByLabel('Bio').isVisible()));
    await tabs.getByRole('tab', { name: /Details/ }).click();
    assert.equal(await tabs.getByRole('tab', { name: /Details/ }).getAttribute('aria-selected'), 'true');
    assert.ok(await page.getByLabel('Bio').isVisible());
    assert.ok(page.url().includes('tab=details'), 'tab persisted in the query string');
    await page.keyboard.press('ArrowRight');
    assert.equal(await tabs.getByRole('tab', { name: /About/ }).getAttribute('aria-selected'), 'true');
    assert.ok(await page.getByText('This is sanitized HTML.').isVisible());
    assert.equal(await page.locator('.fi-sc-rich-content script').count(), 0);
    await tabs.getByRole('tab', { name: /Details/ }).click();
    await page.getByLabel('Bio').fill('**Bold** bio');
    await page.getByLabel('Tags').fill('alpha, beta, gamma, delta, epsilon');
    await page.getByLabel('Color').fill('#10b981');
    await page.getByLabel('Settings').fill('{"theme":"dark","beta":true}');
    await page.getByLabel('Payload').fill('{"id":1,"items":[1,2]}');
    await page.getByLabel('Milestones').fill('[{"Title":"Kickoff","Date":"2026-01-05","Done":true},{"Title":"Launch","Date":"2026-06-01","Done":false}]');
    // Collapsible section: collapsed by default, opens on click.
    const advanced = page.locator('section.fi-sc-section', { has: page.getByRole('heading', { name: 'Advanced' }) });
    assert.ok(!(await advanced.getByText('Grid cell 1').isVisible()));
    await advanced.getByRole('button', { name: /Advanced/ }).click();
    assert.ok(await advanced.getByText('Grid cell 1').isVisible());
    assert.equal(await advanced.getByRole('button', { name: /Advanced/ }).getAttribute('aria-expanded'), 'true');
    await shot('schemas-form.png');
    // Save without a price: the error marks the Pricing tab and the tab opens; the Details tab state survived the morph.
    await page.getByLabel('Price').evaluate(input => { input.removeAttribute('required'); });
    await tabs.getByRole('tab', { name: /Pricing/ }).click();
    await page.getByLabel('Price').fill('');
    await tabs.getByRole('tab', { name: /Details/ }).click();
    await live(() => page.getByRole('button', { name: 'Create record' }).click());
    assert.ok(await tabs.locator('.fi-tabs-item.fi-invalid').count() >= 1, 'tab with errors is marked');
    assert.equal(await tabs.getByRole('tab', { name: /Pricing/ }).getAttribute('aria-selected'), 'true');
    assert.ok(await advanced.getByText('Grid cell 1').isVisible(), 'section stays open across live updates');
    await page.getByLabel('Price').fill('250');
    await page.getByLabel('Featured').check();
    await page.getByRole('button', { name: 'Create record' }).click();
    await page.waitForURL('**/admin/schema-demos');

    // View page: sections, tabs and entries.
    await page.getByRole('link', { name: 'View' }).first().click();
    await page.waitForURL(/\/admin\/schema-demos\/\d+$/);
    assert.ok(await page.getByText('Showcase record').first().isVisible());
    assert.ok(await page.getByText('$250.00').isVisible());
    assert.ok(await page.getByText('Featured record').isVisible(), 'visibility condition reads the record');
    assert.ok(await page.locator('.fi-badge', { hasText: 'alpha' }).isVisible());
    assert.ok(await page.getByRole('button', { name: 'and 1 more' }).isVisible());
    await page.getByRole('button', { name: 'and 1 more' }).click();
    assert.ok(await page.locator('.fi-badge', { hasText: 'epsilon' }).isVisible());
    await shot('schemas-view.png');
    const record = page.getByRole('tablist', { name: 'Record' });
    await record.getByRole('tab', { name: /Data/ }).click();
    assert.ok(await page.getByRole('cell', { name: 'theme' }).isVisible());
    assert.ok(await page.locator('.fi-in-code pre').isVisible());
    assert.ok(await page.getByText('Kickoff').first().isVisible());
    await shot('schemas-view-data.png');
    await record.getByRole('tab', { name: /Content/ }).click();
    assert.ok(await page.locator('.fi-in-text-rich strong', { hasText: 'Bold' }).isVisible());
    await shot('schemas-view-content.png');

    // Wizard: Next validates the step on the server, Back returns, submit on the last step.
    await page.goto(base + '/admin/schema-wizards/create');
    const wizard = page.locator('.fi-sc-wizard');
    assert.ok(await page.getByLabel('Name').isVisible());
    assert.ok(!(await page.getByLabel('Price').isVisible()));
    assert.ok(!(await page.getByRole('button', { name: 'Create record' }).isVisible()), 'wizard replaces the form buttons');
    await live(() => wizard.getByRole('button', { name: 'Next' }).click());
    assert.ok(await page.getByText('Name is required').isVisible() || await page.locator('.fi-invalid').count() > 0, 'step errors shown');
    assert.ok(await page.getByLabel('Name').isVisible(), 'stays on the invalid step');
    await shot('schemas-wizard-errors.png');
    await page.getByLabel('Name').fill('Wizard record');
    await page.getByLabel('Email').fill('wizard@example.test');
    await live(() => wizard.getByRole('button', { name: 'Next' }).click());
    await page.getByLabel('Price').waitFor({ state: 'visible' });
    assert.ok(await wizard.locator('.fi-sc-wizard-header-step.fi-completed').count() === 1);
    await wizard.getByRole('button', { name: 'Back' }).click();
    assert.ok(await page.getByLabel('Name').isVisible());
    await live(() => wizard.getByRole('button', { name: 'Next' }).click());
    await page.getByLabel('Price').fill('99');
    await live(() => wizard.getByRole('button', { name: 'Next' }).click());
    await page.getByLabel('Bio').waitFor({ state: 'visible' });
    assert.ok(await wizard.getByRole('button', { name: 'Create demo' }).isVisible());
    assert.ok(!(await wizard.getByRole('button', { name: 'Next' }).isVisible()));
    await shot('schemas-wizard.png');
    await wizard.getByRole('button', { name: 'Create demo' }).click();
    await page.waitForURL('**/admin/schema-wizards');

    for (const width of [390]) {
      await page.setViewportSize({ width, height: 850 });
      await page.goto(base + '/admin/schema-demos/create');
      assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), 'form fits a phone');
    }
    assert.deepEqual(errors, []);
    console.log('Panel schemas browser: tabs, sections, wizard and infolist entries passed.');
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exit(1); });
