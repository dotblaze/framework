// Island protocol/DOM contracts against deterministic responses; signing and Blade execution have .NET tests.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const runtime = fs.readFileSync(path.join(__dirname, '../../src/DotBlaze/Live/Assets', process.env.LIVE_BUNDLE ?? 'live.js'), 'utf8');
const attr = value => JSON.stringify(value).replaceAll('&', '&amp;').replaceAll('"', '&quot;');
const region = (id, body, extra = '') => `<div live:island-id="${id}" ${extra}>${body}</div>`;
const content = n => `<span id="count">${n}</span><input id="model" live:model.change="Count"><button id="inside" live:click="Increment"><b>Inside</b></button>
  <button id="alpine" x-data x-on:click="$live.$island('stats').Increment()">Alpine</button>${region('inner', '', 'live:island-preserve')}`;
(async () => {
  const browser = await chromium.launch();
  try {
    const page = await browser.newPage();
    const calls = [], errors = [];
    page.on('pageerror', e => errors.push(e.message));
    await page.route('http://island.test/**', async route => {
      if (route.request().url().endsWith('/live.js')) return route.fulfill({ contentType: 'application/javascript', body: runtime });
      if (route.request().method() === 'POST') {
        const payload = route.request().postDataJSON();
        calls.push(payload);
        const snapshot = JSON.parse(payload.snapshot);
        if (payload.updates?.Count !== undefined) snapshot.data.Count = Number(payload.updates.Count);
        if (payload.calls?.some(c => c.method === 'Increment')) snapshot.data.Count++;
        const n = snapshot.data.Count;
        const id = payload.island?.id ?? (payload.island?.name === 'stats' ? 'stats' : payload.island?.name);
        const html = id === 'stats' ? region(id, content(n)) : region(id, `<span data-value="${n}">${n}</span>`);
        return route.fulfill({ json: { snapshot: JSON.stringify(snapshot), checksum: 'next', html: null,
          effects: { islands: id ? [{ id, html, mode: payload.island.mode ?? 'replace' }] : [] } } });
      }
      return route.fulfill({ contentType: 'text/html', body: `<!doctype html><html><head><script defer src="/live.js"></script></head><body>
        <section live:id="main" live:snapshot="${attr({ data: { Count: 0 }, memo: {} })}" live:checksum="test">
          <p id="outside">Outside</p>
          ${region('stats', content(0).replace(region('inner', '', 'live:island-preserve'), region('inner', '<input id="inner-input" value="original">')))}
          <button id="external" live:island="stats" live:click="Increment">External</button>
          <button id="append" live:island.append="feed" live:click="Increment">Append</button>
          <button id="prepend" live:island.prepend="feed" live:click="Increment">Prepend</button>
          ${region('feed', '<span data-value="0">0</span>')}
          ${region('deferred', '<p>Waiting</p>', 'live:island-load="defer"')}
          <div style="height:2500px"></div>
          ${region('lazy', '<p>Loading</p>', 'live:island-load="lazy"')}
        </section></body></html>` });
    });
    await page.goto('http://island.test/');
    await page.waitForFunction(() => document.querySelector('[live\\:island-id="deferred"] [data-value]'));
    assert.equal(calls[0].island.id, 'deferred');
    assert.ok(!calls.some(c => c.island?.id === 'lazy'));
    await page.evaluate(() => { window.originalOutside = document.getElementById('outside'); window.originalInner = document.getElementById('inner-input'); originalInner.value = 'retained'; });
    await page.click('#inside b');
    await page.waitForFunction(() => document.getElementById('count').textContent === '1');
    assert.equal(calls.at(-1).island.id, 'stats');
    assert.deepEqual(await page.evaluate(() => ({ outside: originalOutside === document.getElementById('outside'), inner: originalInner === document.getElementById('inner-input'), value: originalInner.value })), { outside: true, inner: true, value: 'retained' });
    await page.click('#external');
    await page.waitForFunction(() => document.getElementById('count').textContent === '2');
    assert.equal(calls.at(-1).island.name, 'stats');
    await page.click('#alpine');
    await page.waitForFunction(() => document.getElementById('count').textContent === '3');
    await page.locator('#model').fill('9');
    await page.locator('#model').dispatchEvent('change');
    await page.waitForFunction(() => document.getElementById('count').textContent === '9');
    assert.equal(calls.at(-1).island.id, 'stats');
    await page.click('#append');
    await page.waitForFunction(() => document.querySelectorAll('[live\\:island-id="feed"] [data-value]').length === 2);
    await page.click('#prepend');
    await page.waitForFunction(() => document.querySelectorAll('[live\\:island-id="feed"] [data-value]').length === 3);
    assert.deepEqual(await page.locator('[live\\:island-id="feed"] [data-value]').allTextContents(), ['11', '0', '10']);
    await page.evaluate(() => Live.find('main').morph(`<section live:id="main"><p id="outside">Updated</p><div live:island-id="stats" live:island-preserve></div><div live:island-id="lazy" live:island-preserve></div></section>`));
    assert.equal(await page.locator('#count').textContent(), '9');
    assert.equal(await page.locator('#inner-input').inputValue(), 'retained');
    await page.locator('[live\\:island-id="lazy"]').scrollIntoViewIfNeeded();
    await page.waitForFunction(() => document.querySelector('[live\\:island-id="lazy"] [data-value]'));
    assert.equal(calls.filter(c => c.island?.id === 'lazy').length, 1);
    assert.deepEqual(errors, []);
    console.log('✔ island action scope, Alpine, models, nested preservation, append/prepend, lazy/defer, and parent morphing');
  } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
