const { chromium } = require('playwright');
const assert = require('node:assert/strict');
(async () => {
  const browser = await chromium.launch();
  try {
    const page = await browser.newPage();
    const errors = [];
    page.on('pageerror', e => errors.push(e.message));
    await page.goto((process.env.BASE_URL || 'http://127.0.0.1:5077') + '/ui');
    await page.waitForFunction(() => !!window.DotBlazeWidgets);
    // Formatting goes through the WYSIWYG toolbar; the submission value is Markdown.
    const editor = page.locator('[data-ui-preview=editor] [data-ui-rich-editor]');
    await editor.locator('.ql-editor').fill('Rich content');
    await editor.evaluate(el => DotBlazeWidgets.get(el).quill.setSelection(0, 4));
    await editor.locator('.ql-bold').click();
    assert.match(await page.locator('#catalog-editor').inputValue(), /\*\*Rich\*\*/);
    const markdown = '# Heading\n\n**bold** and *italic* and ~~removed~~\n\n- First\n- Second\n\n1. One\n2. Two\n\n> Quoted\n\n[Example](https://example.com)\n\n```\nconst x = "<tag>";\nnext();\n```';
    await editor.evaluate((el, markdown) => { el.querySelector('textarea').value = markdown; DotBlazeWidgets.init(el); }, markdown);
    assert.equal(await editor.locator('.ql-editor h1').textContent(), 'Heading');
    assert.equal(await editor.locator('.ql-editor strong').textContent(), 'bold');
    assert.equal(await editor.locator('.ql-editor s, .ql-editor del, .ql-editor strike').textContent(), 'removed');
    await editor.evaluate(el => { const quill = DotBlazeWidgets.get(el).quill; quill.insertText(quill.getLength() - 1, '\nLast line', 'user'); });
    const serialized = await page.locator('#catalog-editor').inputValue();
    assert.match(serialized, /^# Heading/);
    assert.match(serialized, /\*\*bold\*\*/);
    assert.match(serialized, /~~removed~~/);
    assert.match(serialized, /-\s+First/);
    assert.match(serialized, /1\.\s+One/);
    assert.match(serialized, /> Quoted/);
    assert.match(serialized, /\[Example\]\(https:\/\/example.com\)/);
    assert.match(serialized, /```[\s\S]*const x = "<tag>";[\s\S]*next\(\);[\s\S]*```/);
    assert.doesNotMatch(serialized, /<(p|strong|h1|ol|li|pre)[ >]/);
    await editor.evaluate((el, value) => { el.querySelector('textarea').value = value; DotBlazeWidgets.init(el); }, serialized);
    assert.equal(await editor.locator('.ql-editor h1').textContent(), 'Heading');
    assert.match(await editor.locator('.ql-editor').textContent(), /const x = "<tag>";/);
    await editor.evaluate(el => {
      el.querySelector('textarea').value = '<p>safe<script>window.editorXss=1</script><img src=x onerror="window.editorXss=2"><a href="javascript:alert(1)">bad link</a></p>';
      DotBlazeWidgets.init(el);
    });
    assert.equal(await page.evaluate(() => window.editorXss), undefined);
    assert.equal(await editor.locator('.ql-editor script,.ql-editor img,.ql-editor [onerror],.ql-editor a[href^="javascript:"]').count(), 0);
    await editor.evaluate(el => { el.querySelector('textarea').readOnly = true; DotBlazeWidgets.init(el); });
    assert.equal(await editor.locator('.ql-editor').getAttribute('contenteditable'), 'false');
    assert.equal(await editor.locator('.ql-bold').isDisabled(), true);
    // Custom pickers remain text fields even under mobile emulation, not native date inputs.
    for (const name of ['date-picker','datetime-picker','time-picker']) {
      const input = page.locator('#catalog-' + name);
      assert.equal(await input.getAttribute('type'), 'text');
      assert.equal(await input.evaluate(el => el._flatpickr.config.disableMobile), true);
      await input.click();
      const calendar = page.locator(`[data-ui-preview="${name}"] .flatpickr-calendar.open`);
      await calendar.waitFor();
      await calendar.evaluate(el => Promise.all(el.getAnimations().map(animation => animation.finished)));
      const field = await input.boundingBox(), popup = await calendar.boundingBox();
      const viewport = page.viewportSize();
      assert.ok(popup.x >= 0 && popup.x + popup.width <= viewport.width, `${name}: popup outside viewport horizontally`);
      assert.ok(popup.y >= 0 && popup.y + popup.height <= viewport.height, `${name}: popup outside viewport vertically`);
      assert.ok(Math.min(Math.abs(popup.y - field.y - field.height), Math.abs(field.y - popup.y - popup.height)) <= 3, `${name}: popup detached from input`);
      await input.press('Escape');
      await input.evaluate(el => el._flatpickr.close());
    }
    const date = page.locator('#catalog-date-picker');
    await date.evaluate(el => { el.min = '2026-06-10'; el.max = '2026-06-20'; el.value = '2026-06-15'; DotBlazeWidgets.init(el.closest('[data-ui-picker]')); el._flatpickr.open(); });
    await page.locator('[data-ui-preview=date-picker] .flatpickr-day[aria-label="June 16, 2026"]').click();
    assert.equal(await date.inputValue(), '2026-06-16');
    assert.match(await page.locator('[data-ui-preview=date-picker] .flatpickr-day[aria-label="June 9, 2026"]').getAttribute('class'), /flatpickr-disabled/);
    await page.locator('#catalog-datetime-picker').evaluate(el => el._flatpickr.setDate('2026-06-16T14:35', true));
    assert.equal(await page.locator('#catalog-datetime-picker').inputValue(), '2026-06-16T14:35');
    await page.locator('#catalog-time-picker').evaluate(el => el._flatpickr.setDate('09:45', true));
    assert.equal(await page.locator('#catalog-time-picker').inputValue(), '09:45');
    console.log('✔ Quill formatting/sanitization/readonly and Flatpickr custom date/datetime/time values and bounds');
    const chart = page.locator('[data-ui-chart]');
    assert.equal(await chart.evaluate(el => DotBlazeWidgets.get(el).instance.getOption().series[0].type), 'line');
    assert.equal(await chart.evaluate(el => DotBlazeWidgets.get(el).instance.getOption().series.length), 2);
    const light = await chart.evaluate(el => DotBlazeWidgets.get(el).instance.getOption().series.map(s => s.itemStyle.color));
    await page.evaluate(() => document.documentElement.classList.add('dark'));
    await page.waitForFunction(first => DotBlazeWidgets.get(document.querySelector('[data-ui-chart]')).instance.getOption().series[0].itemStyle.color !== first, light[0]);
    assert.notDeepEqual(await chart.evaluate(el => DotBlazeWidgets.get(el).instance.getOption().series.map(s => s.itemStyle.color)), light);
    await chart.evaluate(el => { el.dataset.chartType = 'bar'; el.setAttribute('data-stacked', ''); DotBlazeWidgets.init(el); });
    assert.equal(await chart.evaluate(el => DotBlazeWidgets.get(el).instance.getOption().series[0].type), 'bar');
    assert.equal(await chart.evaluate(el => DotBlazeWidgets.get(el).instance.getOption().series[0].stack), 'total');
    await chart.evaluate(el => { el.querySelector('tbody td').textContent = 'not-a-number'; DotBlazeWidgets.init(el); });
    assert.match(await chart.locator('[data-ui-chart-error]').textContent(), /finite values/);
    assert.equal(await chart.locator('details').getAttribute('open'), '');
    console.log('✔ ECharts multiseries line/bar/stacked rendering, theme updates and invalid-data fallback');
    // Actual pointer drag between columns and within a column, with serialized order checked afterwards.
    const board = page.locator('#catalog-kanban');
    await board.scrollIntoViewIfNeeded();
    const handle = board.locator('[data-ui-card=draft] [data-ui-drag-handle]');
    const destination = board.locator('[data-ui-column=done]');
    const from = await handle.boundingBox(), to = await destination.boundingBox();
    await page.mouse.move(from.x + from.width / 2, from.y + from.height / 2);
    await page.mouse.down();
    await page.mouse.move(from.x + from.width / 2 + 8, from.y + from.height / 2 + 8, { steps: 5 });
    await page.mouse.move(to.x + to.width / 2, to.y + to.height - 10, { steps: 25 });
    await page.mouse.up();
    await page.waitForFunction(() => JSON.parse(document.querySelector('#catalog-kanban [data-ui-kanban-state]').value).done.includes('draft'));
    assert.deepEqual(await board.locator('[data-ui-kanban-state]').evaluate(el => JSON.parse(el.value)), { todo: [], done: ['research', 'draft'] });
    await page.getByRole('button', { name: 'Move up: Write draft', exact: true }).click();
    assert.deepEqual(await board.locator('[data-ui-kanban-state]').evaluate(el => JSON.parse(el.value)), { todo: [], done: ['draft', 'research'] });
    assert.match(await board.locator('[data-ui-kanban-status]').textContent(), /Moved draft/);
    // Removals release library instances; remounts/navigation must not retain popup DOM.
    await page.evaluate(() => {
      window.oldPicker = document.querySelector('#catalog-time-picker').closest('[data-ui-picker]');
      window.oldInstance = DotBlazeWidgets.get(oldPicker).fp;
      oldPicker.remove();
    });
    await page.waitForFunction(() => !DotBlazeWidgets.get(window.oldPicker));
    assert.equal(await page.evaluate(() => !!document.querySelector('.flatpickr-calendar') && !oldInstance.calendarContainer?.isConnected), true);
    await page.evaluate(() => {
      window.widgetsBeforeNavigation = [...document.querySelectorAll('[data-ui-rich-editor],[data-ui-picker],[data-ui-chart],[data-ui-kanban]')];
      Live.navigate('/');
    });
    await page.waitForFunction(() => !document.querySelector('#catalog-kanban'));
    assert.equal(await page.evaluate(() => widgetsBeforeNavigation.every(el => !DotBlazeWidgets.get(el))), true);
    assert.equal(await page.locator('.flatpickr-calendar').count(), 0);
    assert.deepEqual(errors, []);
    console.log('✔ SortableJS actual cross-column drag, keyboard reorder, form serialization and widget navigation cleanup');
  } finally { await browser.close(); }
})().catch(e => { console.error(e); process.exitCode = 1; });
