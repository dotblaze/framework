// Run against SampleApp: native controls and real Live responses, with a gated request to observe loading.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const base = process.env.BASE_URL || 'http://127.0.0.1:5077';
(async () => {
  const browser = await chromium.launch();
  try {
    const page = await browser.newPage();
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.goto(base + '/ui');
    await page.waitForFunction(() => window.Live?.all().length > 0);
    assert.equal(await page.locator('x-ui\\:input, x-ui\\:button').count(), 0);
    assert.equal(await page.locator('#ui-updates').isChecked(), false);
    assert.equal(await page.getByLabel('Name', { exact: true }).getAttribute('id'), 'ui-name');
    assert.equal(await page.locator('#ui-name').getAttribute('aria-describedby'), 'ui-name-description');
    assert.equal(await page.locator('#ui-disabled').isDisabled(), true);
    assert.equal(await page.locator('#ui-save').isDisabled(), false);
    await page.click('#ui-save');
    await page.waitForSelector('#ui-name-error');
    assert.equal(await page.locator('#ui-name').getAttribute('aria-invalid'), 'true');
    assert.equal(await page.locator('#ui-name').getAttribute('aria-describedby'), 'ui-name-description ui-name-error');

    await page.fill('#ui-name', 'Ada');
    await page.keyboard.press('Tab');
    await page.waitForFunction(() => !document.querySelector('#ui-name-error'));
    assert.equal(await page.evaluate(() => document.activeElement.id), 'ui-bio');
    await page.fill('#ui-bio', 'A short biography');
    await page.selectOption('#ui-visibility', 'public');
    await page.focus('#ui-updates');
    await page.keyboard.press('Space');
    await page.keyboard.press('Tab');
    assert.equal(await page.evaluate(() => document.activeElement.id), 'ui-save');

    let release;
    const gate = new Promise(resolve => { release = resolve; });
    await page.route('**/_live/**', async route => { await gate; await route.continue(); });
    try {
      await page.keyboard.press('Enter');
      await page.waitForFunction(() => document.querySelector('#ui-save').disabled);
      await page.waitForFunction(() => getComputedStyle(document.querySelector('#ui-save [role=status]')).display !== 'none').catch(async error => {
        console.error(await page.locator('#ui-save').evaluate(el => el.outerHTML));
        throw error;
      });
      assert.equal(await page.locator('#ui-save [role=status]').textContent(), 'Validating…');
    } finally { release(); }
    await page.waitForFunction(() => document.querySelector('#ui-status').textContent.includes('Validated.'));
    assert.equal(await page.locator('#ui-save').isDisabled(), false);
    assert.equal(await page.locator('#ui-disabled').isDisabled(), true);
    assert.equal(await page.locator('#ui-save [role=status]').isVisible(), false);
    // Native disabled submit buttons can lose focus; text-input focus across a morph is checked above.
    assert.equal(await page.locator('#ui-name').inputValue(), 'Ada');
    assert.equal(await page.locator('#ui-bio').inputValue(), 'A short biography');
    assert.equal(await page.locator('#ui-visibility').inputValue(), 'public');
    assert.equal(await page.locator('#ui-updates').isChecked(), true);
    assert.equal(await page.evaluate(() => getComputedStyle(document.querySelector('#ui-save')).backgroundColor), 'rgb(39, 39, 42)');
    await page.uncheck('#ui-updates');
    const response = page.waitForResponse(r => r.url().includes('/_live/') && r.request().method() === 'POST');
    await page.click('#ui-save');
    await response;
    await page.waitForFunction(() => !document.querySelector('#ui-save').disabled);
    assert.equal(await page.locator('#ui-updates').isChecked(), false);
    await page.evaluate(() => document.documentElement.classList.add('dark'));
    assert.equal(await page.evaluate(() => getComputedStyle(document.querySelector('#ui-save')).backgroundColor), 'rgb(255, 255, 255)');
    assert.equal(await page.evaluate(() => getComputedStyle(document.querySelector('#ui-save')).color), 'rgb(39, 39, 42)');
    await page.evaluate(() => {
      document.documentElement.style.setProperty('--color-accent', '#7e22ce');
      document.documentElement.style.setProperty('--color-accent-foreground', '#ffffff');
    });
    assert.equal(await page.evaluate(() => getComputedStyle(document.querySelector('#ui-save')).backgroundColor), 'rgb(126, 34, 206)');
    assert.equal(await page.evaluate(() => getComputedStyle(document.querySelector('#ui-save')).color), 'rgb(255, 255, 255)');
    // Utility classes override kit styles (kit CSS is in the `components` layer) and combine with variants/parts.
    await page.evaluate(() => document.documentElement.classList.remove('dark'));
    const style = (selector, property) => page.locator(selector).first().evaluate((el, property) => getComputedStyle(el)[property], property);
    const emerald = await page.evaluate(() => {
      const probe = document.createElement('div');
      probe.className = 'bg-emerald-600';
      document.body.append(probe);
      const color = getComputedStyle(probe).backgroundColor;
      probe.remove();
      return color;
    });
    assert.ok(parseFloat(await style('#custom-button', 'borderRadius')) >= 9999, 'pill radius');
    assert.equal(await style('#custom-button', 'backgroundColor'), emerald);
    assert.equal(await style('#custom-button', 'paddingLeft'), '24px');
    assert.equal(await style('#custom-secondary', 'borderTopStyle'), 'dashed');
    assert.equal(await style('#custom-secondary', 'height'), '32px');
    assert.equal(await style('#custom-link', 'height'), '40px');
    assert.equal(await style('#custom-link', 'textDecorationLine'), 'underline');
    assert.equal(await style('#custom-input', 'height'), '48px');
    assert.ok(parseFloat(await style('#custom-input', 'borderTopLeftRadius')) >= 9999, 'pill radius');
    assert.equal(await style('label[for=custom-input]', 'textTransform'), 'uppercase');
    assert.equal(await style('#custom-input-description', 'fontStyle'), 'italic');
    assert.equal(await style('#custom-checkbox', 'width'), '24px');
    assert.equal(await style('#custom-checkbox', 'backgroundColor'), emerald);
    assert.equal(await style('#custom-avatar', 'borderTopLeftRadius'), '8px');
    assert.equal(await style('#custom-avatar', 'backgroundColor'), emerald);
    assert.equal(await page.locator('#custom-combobox').evaluate(el => getComputedStyle(el.parentElement).maxWidth), '384px');
    assert.equal(await page.locator('#custom-combobox').evaluate(el => el.parentElement.className), 'ui-combobox max-w-sm ui-combobox-ready');
    const tags = page.locator('#custom-combobox-search');
    assert.equal(await tags.locator('xpath=..').evaluate(el => getComputedStyle(el).borderTopLeftRadius), '16px');
    assert.ok(parseFloat(await style('#custom-combobox ~ .ui-combobox-ui .ui-combobox-chip', 'borderTopLeftRadius')) >= 9999, 'pill radius');
    await tags.click();
    assert.equal(await style('#custom-combobox-listbox', 'borderTopLeftRadius'), '16px');
    assert.equal(await style('#custom-combobox-listbox [role=option]', 'borderTopLeftRadius'), '12px');
    await page.keyboard.press('Escape');
    assert.deepEqual(errors, []);
    console.log('✔ UI kit: labels, validation, keyboard/focus, native controls, loading, disabled state, CSS and Live round trip');
  } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
