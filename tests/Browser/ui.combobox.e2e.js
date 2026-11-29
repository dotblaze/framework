// Run against SampleApp (/ui): the searchable combobox enhancement, its native fallback, and Live round trips.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const base = process.env.BASE_URL || 'http://127.0.0.1:5077';
const values = (page, id) => page.evaluate(id => [...document.getElementById(id).selectedOptions].map(o => o.value), id);
const options = (page, id) => page.locator(`#${id}-listbox [role=option]`).allTextContents();
const chips = (page, id) => page.locator(`#${id}-search`).locator('xpath=..').locator('.ui-combobox-chip-label').allTextContents();

(async () => {
  const browser = await chromium.launch();
  try {
    // Without JavaScript the native select is the whole control.
    const plain = await browser.newPage({ javaScriptEnabled: false });
    await plain.goto(base + '/ui');
    assert.equal(await plain.locator('#ui-languages').isVisible(), true);
    assert.equal(await plain.locator('#ui-languages-search').count(), 0);
    await plain.close();

    const page = await browser.newPage();
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.goto(base + '/ui');
    await page.waitForFunction(() => window.Live?.all().length > 0 && document.querySelector('#ui-languages-search'));

    // Single: accessible wiring, label focus, filtering, keyboard selection, Escape restores.
    const country = page.locator('#catalog-country-search');
    assert.equal(await country.getAttribute('role'), 'combobox');
    assert.equal(await country.getAttribute('aria-expanded'), 'false');
    assert.equal(await country.inputValue(), 'Indonesia');
    assert.equal(await page.locator('#catalog-country').getAttribute('tabindex'), '-1');
    await page.locator('label[for=catalog-country]').click();
    assert.equal(await page.evaluate(() => document.activeElement.id), 'catalog-country-search');
    assert.equal(await country.getAttribute('aria-label'), 'Country');
    assert.equal(await page.locator('label[for=catalog-country]').getAttribute('id'), null);
    await page.keyboard.press('ArrowDown');
    assert.equal(await country.getAttribute('aria-expanded'), 'true');
    assert.equal(await country.inputValue(), '');
    assert.equal(await country.getAttribute('placeholder'), 'Indonesia');
    assert.equal(await page.locator('#catalog-country-listbox [data-active]').textContent(), 'Indonesia');
    await page.keyboard.type('NE');
    assert.deepEqual(await options(page, 'catalog-country'), ['Indonesia', 'Netherlands']);
    await page.keyboard.press('ArrowDown');
    assert.equal(await country.getAttribute('aria-activedescendant'), await page.locator('#catalog-country-listbox [role=option]', { hasText: 'Netherlands' }).getAttribute('id'));
    await page.keyboard.press('Enter');
    assert.equal(await country.getAttribute('aria-expanded'), 'false');
    assert.equal(await country.inputValue(), 'Netherlands');
    assert.deepEqual(await values(page, 'catalog-country'), ['nl']);
    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('End');
    assert.equal(await page.locator('#catalog-country-listbox [data-active]').textContent(), 'United States');
    await page.keyboard.press('Home');
    assert.equal(await page.locator('#catalog-country-listbox [data-active]').textContent(), 'Select a country…');
    await page.keyboard.type('zzz');
    assert.deepEqual(await options(page, 'catalog-country'), []);
    assert.equal(await page.locator('#catalog-country-listbox .ui-combobox-empty').textContent(), 'No results');
    await page.keyboard.press('Escape');
    assert.equal(await country.inputValue(), 'Netherlands');
    assert.deepEqual(await values(page, 'catalog-country'), ['nl']);
    await country.click();
    await page.locator('#catalog-country-listbox [role=option]', { hasText: 'Japan' }).click();
    assert.deepEqual(await values(page, 'catalog-country'), ['jp']);
    assert.equal(await country.inputValue(), 'Japan');

    // Multiple: groups, toggling with checks, chips, Backspace and remove buttons; clicking outside closes.
    const catalog = page.locator('#catalog-languages-search');
    assert.deepEqual(await chips(page, 'catalog-languages'), ['Indonesian', 'Javanese', 'English']);
    await catalog.click();
    assert.equal(await page.locator('#catalog-languages-listbox').getAttribute('aria-multiselectable'), 'true');
    assert.deepEqual(await page.locator('#catalog-languages-listbox .ui-combobox-group').allTextContents(), ['Southeast Asia', 'Other']);
    await page.keyboard.type('an');
    assert.deepEqual(await options(page, 'catalog-languages'), ['Indonesian', 'Javanese', 'Sundanese', 'Japanese', 'Spanish']);
    assert.equal(await page.locator('#catalog-languages-listbox [role=option]', { hasText: 'Javanese' }).getAttribute('aria-selected'), 'true');
    await page.locator('#catalog-languages-listbox [role=option]', { hasText: 'Spanish' }).click();
    assert.equal(await catalog.inputValue(), '');
    assert.equal(await page.locator('#catalog-languages-listbox').isVisible(), true);
    assert.deepEqual(await values(page, 'catalog-languages'), ['id', 'jv', 'en', 'es']);
    await page.keyboard.press('Backspace');
    assert.deepEqual(await values(page, 'catalog-languages'), ['id', 'jv', 'en']);
    await page.getByRole('button', { name: 'Remove Javanese' }).click();
    assert.deepEqual(await values(page, 'catalog-languages'), ['id', 'en']);
    assert.equal(await page.evaluate(() => document.activeElement.id), 'catalog-languages-search');
    await page.locator('h1').click();
    assert.equal(await page.locator('#catalog-languages-listbox').isVisible(), false);

    // Live: Enter selects instead of submitting, the selection round-trips, and the UI survives morphs.
    await page.fill('#ui-name', 'Ada');
    const blurred = page.waitForResponse(r => r.url().includes('/_live/') && r.request().method() === 'POST');
    await page.locator('#ui-languages-search').click();   // the name field validates on blur
    await blurred;
    // That response morphed the component while the combobox was open: it must keep its node, focus, and list.
    await page.waitForTimeout(100);
    assert.equal(await page.evaluate(() => document.activeElement.id), 'ui-languages-search');
    assert.equal(await page.locator('#ui-languages-search').getAttribute('aria-expanded'), 'true');
    let posts = 0;
    page.on('request', request => { if (request.url().includes('/_live/') && request.method() === 'POST') posts++; });
    await page.keyboard.type('jav');
    await page.keyboard.press('Enter');
    await page.waitForTimeout(300);
    assert.equal(posts, 0);
    assert.deepEqual(await values(page, 'ui-languages'), ['en', 'jv']);
    await page.keyboard.press('Escape');
    let response = page.waitForResponse(r => r.url().includes('/_live/') && r.request().method() === 'POST');
    await page.click('#ui-save');
    await response;
    await page.waitForFunction(() => document.querySelector('#ui-status').textContent.includes('Validated.'));
    assert.deepEqual(await chips(page, 'ui-languages'), ['English', 'Javanese']);
    assert.deepEqual(await values(page, 'ui-languages'), ['en', 'jv']);
    assert.deepEqual(await page.evaluate(() => Live.all().find(c => c.el.querySelector('#ui-languages')).get('Languages')), ['en', 'jv']);

    // Server validation state is mirrored onto the search input.
    await page.locator('#ui-languages-search').click();
    await page.keyboard.press('Backspace');
    await page.keyboard.press('Backspace');
    await page.keyboard.press('Escape');
    response = page.waitForResponse(r => r.url().includes('/_live/') && r.request().method() === 'POST');
    await page.click('#ui-save');
    await response;
    await page.waitForSelector('#ui-languages-error');
    assert.equal(await page.locator('#ui-languages-error').textContent(), 'Choose at least one language.');
    assert.equal(await page.locator('#ui-languages-search').getAttribute('aria-invalid'), 'true');
    assert.equal(await page.locator('#ui-languages-search').getAttribute('aria-describedby'), 'ui-languages-description ui-languages-error');
    assert.equal(await page.locator('#ui-languages').getAttribute('tabindex'), '-1');
    await page.locator('#ui-languages-search').click();
    await page.keyboard.type('indo');
    await page.keyboard.press('Enter');
    await page.keyboard.press('Escape');
    response = page.waitForResponse(r => r.url().includes('/_live/') && r.request().method() === 'POST');
    await page.click('#ui-save');
    await response;
    await page.waitForFunction(() => !document.querySelector('#ui-languages-error'));
    assert.equal(await page.locator('#ui-languages-search').getAttribute('aria-invalid'), 'false');
    assert.deepEqual(await chips(page, 'ui-languages'), ['Indonesian']);

    assert.deepEqual(errors, []);
    console.log('✔ UI combobox: native fallback, search, keyboard, single/multiple selection, Live round trip and morphs');
  } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
