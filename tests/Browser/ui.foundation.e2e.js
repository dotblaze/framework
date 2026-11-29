const { chromium } = require('playwright');
const assert = require('node:assert/strict');
(async () => {
  const browser = await chromium.launch();
  try {
    const page = await browser.newPage();
    const errors = [];
    page.on('pageerror', e => errors.push(e.message));
    await page.goto((process.env.BASE_URL || 'http://127.0.0.1:5077') + '/ui');
    const accordion = page.locator('[data-ui-preview=accordion] details');
    assert.equal(await accordion.count(), 2);
    assert.equal(await accordion.first().getAttribute('open'), '');
    await accordion.nth(1).locator('summary').focus();
    await page.keyboard.press('Enter');
    assert.equal(await accordion.nth(1).evaluate(el => el.open), true);
    assert.equal(await accordion.first().evaluate(el => el.open), false);
    const radios = page.locator('[data-ui-preview=radio] input');
    await radios.first().focus();
    await page.keyboard.press('ArrowRight');
    assert.equal(await radios.nth(1).isChecked(), true);
    assert.equal(await radios.nth(2).isDisabled(), true);
    const slider = page.locator('[data-ui-preview=slider] input');
    await slider.focus();
    await page.keyboard.press('ArrowRight');
    assert.equal(await slider.inputValue(), '55');
    const switches = page.locator('[data-ui-preview=switch] input');
    await switches.first().focus();
    await page.keyboard.press('Space');
    assert.equal(await switches.first().isChecked(), false);
    assert.equal(await switches.last().isDisabled(), true);
    const toggle = page.locator('[data-ui-preview=toggle] input').first();
    await toggle.focus();
    await page.keyboard.press('Space');
    assert.equal(await toggle.isChecked(), false);
    assert.equal(await page.locator('[data-ui-preview=heading] h2').count(), 1);
    assert.equal(await page.locator('[data-ui-preview=progress] progress').evaluate(el => el.position), .65);
    assert.equal(await page.locator('[data-ui-preview=skeleton] [aria-hidden=true]').count(), 3);
    assert.equal(await page.locator('[data-ui-preview=breadcrumbs] [aria-current=page]').textContent(), 'Settings');
    const submitted = await page.evaluate(() => {
      const form = document.createElement('form');
      for (const name of ['radio', 'slider', 'switch', 'toggle'])
        form.append(document.querySelector(`[data-ui-preview=${name}]`).cloneNode(true));
      return Object.fromEntries(new FormData(form));
    });
    assert.equal(submitted.delivery, 'sms');
    assert.equal(submitted.volume, '55');
    assert.equal(submitted.notifications, undefined);
    assert.equal(submitted.bold, undefined);
    assert.deepEqual(errors, []);
    console.log('✔ foundational UI: accordion keyboard/exclusive, radio, slider, switch/toggle form semantics and accessibility markup');
  } finally { await browser.close(); }
})().catch(e => { console.error(e); process.exitCode = 1; });
