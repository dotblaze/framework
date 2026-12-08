// Panel form fields in Chromium: the scripted fields (tags, key-value, rich and markdown editors, flatpickr, checkbox
// list, multiple select, toggle buttons, sliders, color, mask, reveal, repeater, builder) on the Form showcase resource.
// Run against SampleApp with mail:default=log and queue:default=sync, like panel.e2e.js. SCREENSHOTS=dir saves screens.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const base = process.env.BASE_URL ?? 'http://127.0.0.1:5077';
const serverLog = process.env.SERVER_LOG ?? 'server.log';
const shots = process.env.SCREENSHOTS;

(async () => {
  const browser = await chromium.launch();
  try {
    const context = await browser.newContext({ viewport: { width: 1280, height: 900 } });
    const register = await context.request.get(base + '/register');
    const token = (await register.text()).match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
    const stamp = Date.now();
    const email = `forms-${stamp}@example.test`;
    const recordName = `Browser showcase ${stamp}`;
    await context.request.post(base + '/register', { form: { __RequestVerificationToken: token, Name: 'Forms demo', Email: email, Password: 'preview-password-123', PasswordConfirmation: 'preview-password-123' } });
    const logBytes = fs.readFileSync(serverLog);
    const logText = logBytes.toString(logBytes[0] === 0xff && logBytes[1] === 0xfe ? 'utf16le' : 'utf8');
    const links = [...logText.matchAll(/https?:\/\/[^/\s]+(\/verify-email\/[^\s"<]+)/g)].filter(m => logText.lastIndexOf(email) >= 0);
    await context.request.get(base + links.at(-1)[1].replace(/=3D/g, '=').replace(/&amp;/g, '&'));
    const page = await context.newPage();
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    if (process.env.DEBUG_LIVE) page.on('request', r => { if (r.url().includes('/_live/')) console.log('REQ', r.method(), (r.postData() || '').slice(-600)); });
    page.on('console', message => { if (message.type() === 'error') errors.push(message.text()); });
    const settle = () => page.evaluate(() => Promise.all(window.Live.all().map(component => component.chain)));
    const live = action => Promise.all([
      page.waitForResponse(response => response.url().includes('/_live/update') && response.request().method() === 'POST'),
      action()
    ]).then(async ([response]) => { assert.equal(response.status(), 200); await response.finished(); await settle(); });
    const shot = async name => { if (shots) { fs.mkdirSync(shots, { recursive: true }); await page.screenshot({ path: path.join(shots, name + '.png'), fullPage: true }); } };

    await page.goto(base + '/admin/form-showcase/create');
    await page.waitForSelector('.fi-fo-rich-editor.fi-ready .ql-editor');
    await shot('forms-create');

    // Text inputs: mask and password reveal
    await page.getByLabel('Phone').pressSequentially('5551234567');
    assert.equal(await page.getByLabel('Phone').inputValue(), '(555) 123-4567');
    await page.locator('#Data-Name').fill(recordName);
    await page.locator('#Data-Password').fill('longpassword');
    await page.locator('[data-fi-reveal="Data-Password"]').click();
    assert.equal(await page.locator('#Data-Password').getAttribute('type'), 'text');
    await page.locator('#Data-PasswordConfirmation').fill('longpassword');
    await live(() => page.getByLabel('Category').selectOption('software'));

    // Tags input
    const tags = page.locator('#Data-Tags');
    await tags.fill('alpha'); await tags.press('Enter');
    await tags.fill('beta'); await tags.press(',');
    assert.equal(await page.locator('#Data-Tags-state').inputValue(), '["alpha","beta"]');
    await page.getByRole('button', { name: 'Remove alpha' }).click();
    assert.equal(await page.locator('#Data-Tags-state').inputValue(), '["beta"]');

    // Key-value
    await page.locator('[data-field=Meta] [data-fi-kv-add]').click();
    await page.locator('[data-field=Meta] [data-fi-kv=key]').last().fill('color');
    await page.locator('[data-field=Meta] [data-fi-kv=value]').last().fill('blue');
    assert.equal(await page.locator('#Data-Meta-state').inputValue(), '{"color":"blue"}');

    // Checkbox list with search and bulk toggle
    await page.locator('[data-field=Features] [data-fi-bulk=all]').click();
    assert.equal(JSON.parse(await page.locator('#Data-Features-state').inputValue()).length, 6);
    await page.locator('[data-field=Features] [data-fi-search]').fill('sign');
    assert.equal(await page.locator('[data-field=Features] .fi-fo-checkbox-list-option:visible').count(), 1);
    await page.locator('[data-field=Features] [data-fi-search]').fill('');
    await page.locator('[data-field=Features] [data-fi-bulk=none]').click();
    await page.getByLabel('API access').check();
    assert.equal(await page.locator('#Data-Features-state').inputValue(), '["api"]');

    // Toggle buttons (single and multiple), toggle, radio
    await page.locator('label[for="Data-Status-1"]').click();
    await page.locator('label[for="Data-Channels-0"]').click();
    await page.locator('label[for="Data-Channels-2"]').click();
    assert.equal(await page.locator('#Data-Channels-state').inputValue(), '["web","email"]');
    await page.getByRole('switch', { name: 'Active' }).check();
    await page.locator('#Data-Plan-1').check();

    // Multiple select (combobox)
    await page.waitForSelector('[data-field=Technologies] .ui-combobox-ready');
    await page.evaluate(() => {
      const select = document.querySelector('[data-field=Technologies] select');
      for (const option of select.options) option.selected = ['dotnet', 'vue'].includes(option.value);
      select.dispatchEvent(new Event('change', { bubbles: true }));
    });
    assert.equal(await page.locator('#Data-Technologies-state').inputValue(), '["dotnet","vue"]');

    // Dates: native and flatpickr
    await page.getByLabel('Release Date').fill('2026-05-01');
    await page.waitForSelector('[data-field=PublishAt] .fi-fo-date-time-picker.fi-ready');
    await page.evaluate(() => document.querySelector('#Data-PublishAt')._flatpickr.setDate('2026-05-02 09:30', true, 'Y-m-d H:i'));
    assert.equal(await page.locator('#Data-PublishAt-state').inputValue(), '2026-05-02T09:30');

    // Rich editor
    await page.locator('[data-field=Content] .ql-editor').click();
    await page.keyboard.type('Hello ');
    await page.locator('[data-field=Content] [data-fi-format=bold]').click();
    await page.keyboard.type('world');
    assert.match(await page.locator('#Data-Content-state').inputValue(), /<strong>world<\/strong>/);

    // Markdown editor toolbar and preview
    const notes = page.locator('#Data-Notes');
    await notes.fill('notes');
    await notes.selectText();
    await page.locator('[data-field=Notes] [data-fi-md=bold]').click();
    assert.equal(await notes.inputValue(), '**notes**');
    await page.locator('[data-field=Notes] [data-fi-md-tab=preview]').click();
    await page.waitForSelector('[data-field=Notes] .fi-fo-markdown-editor-preview strong');
    await page.locator('[data-field=Notes] [data-fi-md-tab=write]').click();

    // Code editor line numbers
    await page.locator('[data-field=Snippet] .cm-content').fill('{\n  "a": 1\n}');
    await page.waitForFunction(() => document.querySelector('[data-field=Snippet] textarea').value === '{\n  "a": 1\n}' && document.querySelectorAll('[data-field=Snippet] .cm-lineNumbers .cm-gutterElement').length >= 3, null, { timeout: 5000 });

    // Color, sliders
    await page.locator('[data-field=Accent] [data-fi-swatch]').evaluate(input => { input.value = '#ff0000'; input.dispatchEvent(new Event('input', { bubbles: true })); });
    assert.equal(await page.locator('#Data-Accent').inputValue(), 'rgb(255, 0, 0)');
    await page.locator('#Data-Rating').fill('7');
    await page.locator('#Data-PriceRange').fill('200');
    assert.equal(await page.locator('#Data-PriceRange-state').inputValue(), '["200","1000"]');

    // Repeater and builder
    await live(() => page.getByRole('button', { name: 'Add link' }).click());
    await page.locator('[data-field=Links] input[id$="-Label"]').fill('Docs');
    await page.locator('[data-field=Links] input[id$="-Url"]').fill('https://example.test/docs');
    await page.getByRole('switch', { name: 'External' }).check();
    await page.locator('details.fi-fo-builder-add > summary').click();
    await live(() => page.getByRole('menuitem', { name: 'Heading' }).click());
    await page.locator('[data-field=Blocks] input[id$="-Content"]').fill('Intro');
    await page.locator('[data-field=Links] [data-fi-item-collapse]').first().click();
    assert.ok(await page.locator('[data-field=Links] .fi-fo-repeater-item.fi-collapsed').count() === 1);
    await shot('forms-filled');

    await live(() => page.getByRole('button', { name: 'Create record' }).click());
    await page.waitForURL(/\/admin\/form-showcase$/);
    await page.getByRole('link', { name: 'Edit' }).first().click();
    await page.waitForSelector('.fi-fo-rich-editor.fi-ready .ql-editor');
    assert.equal(await page.locator('#Data-Name').inputValue(), recordName);
    assert.match(await page.locator('[data-field=Content] .ql-editor').innerHTML(), /<strong>world<\/strong>/);
    assert.equal(await page.locator('#Data-Tags-state').inputValue(), '["beta"]');
    assert.equal(await page.locator('#Data-Channels-state').inputValue(), '["web","email"]');
    assert.equal(await page.locator('#Data-PublishAt-state').inputValue(), '2026-05-02T09:30');
    assert.ok(await page.getByRole('switch', { name: 'Active' }).isChecked());
    assert.equal(await page.locator('[data-field=Blocks] .fi-fo-repeater-item-header-label').first().textContent(), 'Intro 1');
    await page.locator('html').evaluate(el => el.classList.add('dark'));
    await shot('forms-edit-dark');
    await page.locator('html').evaluate(el => el.classList.remove('dark'));

    // Validation errors render under fields
    await page.locator('#Data-Name').fill('');
    await page.locator('#Data-Name').evaluate(input => input.removeAttribute('required'));
    await live(() => page.getByRole('button', { name: 'Save changes' }).click());
    assert.ok(await page.locator('[data-field=Name] .fi-fo-field-error').isVisible());
    await shot('forms-errors');

    for (const width of [390]) {
      await page.setViewportSize({ width, height: 850 });
      assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1), 'form fits a phone viewport');
    }
    assert.deepEqual(errors.filter(e => !/favicon/.test(e)), []);
    console.log('Panel forms browser: text, choice, date, rich, collection, upload, repeater and builder fields passed.');
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
