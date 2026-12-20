// Browser contracts against deterministic HTTP fixtures; server signing/authorization is covered by the .NET tests.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const assets = path.join(__dirname, '../../src/DotBlaze/Live/Assets');
const runtime = fs.readFileSync(path.join(assets, 'live.js'), 'utf8');
const attr = value => JSON.stringify(value).replaceAll('&', '&amp;').replaceAll('"', '&quot;');
const component = (id, data, body, memo = {}, initial = true, extra = '') =>
  `<section live:id="${id}" ${extra} ${initial ? `live:snapshot="${attr({ data, memo })}" live:checksum="test"` : ''}>${body}</section>`;
const defaults = () => ({ Name: 'initial', Form: { title: 'original' }, Tags: ['a'], Approved: false, Count: 0, Search: '', Upload: null });
const urlMemo = { url: { Search: { name: 'q', history: true, defaultValue: '', type: 'string' } } };
const mainBody = `
  <input id="nested" live:model="Form.Title">
  <input id="a" type="checkbox" value="a" live:model="Tags">
  <input id="b" type="checkbox" value="b" live:model="Tags">
  <input id="approved" type="checkbox" live:model="Approved">
  <input id="search" live:model="Search">
  <span id="dirty" live:dirty live:target="Form.Title">Unsaved</span>
  <button id="dirty-attr" live:dirty.attr="disabled">Clean only</button>
  <span id="dirty-class" class="base" live:dirty.class="changed"></span>
  <span id="offline" live:offline>Offline</span>
  <button id="confirm" live:click="Increment" live:confirm="Continue?">Increment</button>
  <input id="upload" type="file" live:model="Upload">
  <div x-data="{ name: $live.$entangle('Name') }">
    <input id="entangled" x-model="name"><span id="entangled-text" x-text="name"></span>
  </div>
  <div x-data="{ name: $live.$entangle('Name').live }"><input id="entangled-live" x-model="name"></div>
`;
const main = (data = defaults(), initial = true) => component('main', data, mainBody, urlMemo, initial);
const childMemo = { model: { Parent: 'parent', Property: 'Selected', ChildProperty: 'Value' } };
const parent = (data, initial = true) => component('parent', data, initial
  ? component('child', { Label: data.Label, Value: data.Selected }, '<span>child</span>', childMemo)
  : `<section live:id="child" live:props="${attr({ values: { Label: data.Label, Value: data.Selected }, token: 'signed-parent' })}"></section>`, {}, initial);
const documentHtml = name => `<!doctype html><html><head><title>${name}</title><meta name="live-token" content="token-${name}">
  <script defer src="/_live/live.js?v=test"></script>
  </head><body><a id="next" live:navigate href="/two">Next</a>
  <a id="jump" href="#draft">Draft</a><input id="draft">${main()}
  ${component('other', { Count: 0 }, '<span>other</span>')}
  ${parent({ Label: 'first', Selected: 1 })}
  ${component('lazy', {}, 'placeholder', { lazy: true }, true, 'live:lazy style="margin-top:2500px;height:30px"')}
  <script>window.pageVisits = (window.pageVisits || 0) + 1</script></body></html>`;

(async () => {
  const browser = await chromium.launch();
  try {
    const context = await browser.newContext();
    const page = await context.newPage();
    const errors = [], calls = [];
    let uploadMode = 'ok', heldUpload, rejectUpdate = false;
    page.on('pageerror', e => { errors.push(e.message); console.error('PAGE ERROR', e.message); });
    await page.addInitScript(() => {
      window.hookEvents = [];
      window.uploadEvents = [];
      document.addEventListener('live:init', () => {
        for (const name of ['component.init', 'component.destroy', 'morph.updating', 'morph.updated'])
          Live.hook(name, ({ component }) => hookEvents.push(name + ':' + component.id));
      });
      for (const name of ['start', 'progress', 'finish', 'cancel', 'error'])
        window.addEventListener('live:upload-' + name, e => uploadEvents.push({ name, progress: e.detail.progress }));
    });
    await page.route('http://live.test/**', async route => {
      const url = new URL(route.request().url());
      if (url.pathname === '/_live/live.js') return route.fulfill({ contentType: 'application/javascript', body: runtime });
      if (url.pathname === '/_live/upload') {
        if (uploadMode === 'hold') { heldUpload = route; return; }
        return route.fulfill({ status: uploadMode === 'error' ? 413 : 200, json: uploadMode === 'error' ? { message: 'Too big' } : { tokens: ['uploaded-token'] } });
      }
      if (url.pathname.startsWith('/_live/')) {
        const payload = route.request().postDataJSON();
        calls.push({ path: url.pathname, payload, token: route.request().headers()['requestverificationtoken'] });
        if (rejectUpdate) return route.fulfill({ status: 503, json: { message: 'Try again' } });
        const update = request => {
          const snapshot = JSON.parse(request.snapshot), id = snapshot.memo.id;
          // Fixtures use the component data to identify their rendering, just as their server views do.
          const data = snapshot.data;
          for (const [key, value] of Object.entries(request.updates ?? {})) {
            if (key === 'Form.Title') data.Form.title = value; else data[key] = value;
          }
          if (request.calls?.some(c => c.method === 'Increment')) data.Count++;
          if (request.parent) { assert.equal(request.parent, 'signed-parent'); data.Label = 'second'; data.Value = 2; }
          const lazy = request.calls?.some(c => c.method === '__lazyLoad');
          if (lazy) snapshot.memo.lazy = false;
          return {
            snapshot: JSON.stringify(snapshot), checksum: 'updated',
            html: 'Form' in data ? main(data, false) : 'Selected' in data ? parent(data, false) :
              lazy ? '<section live:id="lazy">loaded</section>' : null,
            effects: {},
          };
        };
        if (payload.components) return route.fulfill({ json: { components: payload.components.map(r => ({ status: 200, body: JSON.stringify(update(r)) })) } });
        return route.fulfill({ json: update(payload) });
      }
      return route.fulfill({ contentType: 'text/html', body: documentHtml(url.pathname.slice(1)) });
    });
    await page.goto('http://live.test/one');
    await page.waitForFunction(() => window.Alpine && Live.find('main'));
    await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))));
    assert.equal(calls.length, 0, 'offscreen lazy component must not send a request');
    assert.equal(await page.inputValue('#nested'), 'original');
    assert.equal(await page.locator('#entangled-text').textContent(), 'initial');
    assert.equal(await page.isChecked('#a'), true);
    assert.equal(await page.isVisible('#dirty'), false);
    await page.fill('#nested', 'edited');
    await page.uncheck('#a'); await page.check('#b'); await page.check('#approved');
    assert.deepEqual(await page.evaluate(() => {
      const c = Live.find('main');
      return { title: c.get('Form.Title'), tags: c.get('Tags'), approved: c.get('Approved') };
    }), { title: 'edited', tags: ['b'], approved: true });
    assert.equal(await page.isVisible('#dirty'), true);
    assert.equal(await page.isDisabled('#dirty-attr'), true);
    assert.equal(await page.locator('#dirty-class').getAttribute('class'), 'base changed');
    await page.evaluate(() => Live.find('main').commit());
    assert.equal(calls.at(-1).payload.updates['Form.Title'], 'edited');
    assert.equal(await page.isVisible('#dirty'), false);
    assert.equal(await page.isDisabled('#dirty-attr'), false);
    console.log('✔ nested binding, checkbox arrays, booleans, and dirty state');

    rejectUpdate = true;
    await page.fill('#nested', 'unsaved after failure');
    await page.evaluate(() => Live.find('main').commit());
    assert.equal(await page.evaluate(() => Live.find('main').get('Form.Title')), 'unsaved after failure');
    assert.equal(await page.isVisible('#dirty'), true);
    rejectUpdate = false;
    await page.evaluate(() => Live.find('main').commit());
    assert.equal(await page.isVisible('#dirty'), false);
    console.log('✔ failed requests retain edits for an explicit retry');

    await context.setOffline(true);
    await page.waitForFunction(() => document.getElementById('offline').style.display !== 'none');
    await context.setOffline(false);
    await page.waitForFunction(() => document.getElementById('offline').style.display === 'none');
    const beforeConfirm = calls.length;
    page.once('dialog', dialog => dialog.dismiss());
    await page.click('#confirm');
    await page.evaluate(() => Live.find('main').chain);
    assert.equal(calls.length, beforeConfirm);
    page.once('dialog', dialog => dialog.accept());
    await page.click('#confirm');
    await page.waitForFunction(() => Live.find('main').data.Count === 1);
    console.log('✔ offline indicators and confirm cancellation/acceptance');

    await page.fill('#entangled', 'from Alpine');
    await page.waitForFunction(() => Live.find('main').get('Name') === 'from Alpine');
    await page.evaluate(() => { const c = Live.find('main'); c.set('Name', 'from component'); return c.commit(); });
    await page.waitForFunction(() => document.getElementById('entangled-text').textContent === 'from component');
    await page.fill('#entangled-live', 'live entangle');
    await page.waitForFunction(() => Live.find('main').data.Name === 'live entangle');
    await page.evaluate(() => { const c = Live.find('main'); c.set('Form', Alpine.reactive({ title: 'proxy value' })); return c.commit(); });
    assert.equal(await page.inputValue('#nested'), 'proxy value');
    console.log('✔ Alpine entanglement in both directions, including .live');

    const beforeBatch = calls.length;
    await page.evaluate(() => Promise.all([Live.find('main').commit(), Live.find('other').commit([{ method: 'Increment' }])]));
    assert.equal(calls.length, beforeBatch + 1);
    assert.equal(calls.at(-1).path, '/_live/batch');
    assert.equal(await page.evaluate(() => Live.find('other').data.Count), 1);
    console.log('✔ independent component requests are bundled');

    await page.evaluate(() => { const p = Live.find('parent'); p.set('Label', 'second'); p.set('Selected', 2); return p.commit(); });
    await page.waitForFunction(() => Live.find('child').data.Label === 'second' && Live.find('child').data.Value === 2);
    await page.evaluate(() => { const c = Live.find('child'); c.set('Value', 3); return c.commit(); });
    await page.waitForFunction(() => Live.find('parent').data.Selected === 3);
    assert.equal(await page.evaluate(() => Live.find('child').data.Value), 3);
    console.log('✔ reactive props and two-way modelable child binding');

    await page.locator('[live\\:id="lazy"]').scrollIntoViewIfNeeded();
    await page.waitForFunction(() => !Live.find('lazy').memo.lazy);
    assert.equal(calls.filter(r => r.payload.calls?.some(c => c.method === '__lazyLoad')).length, 1);
    console.log('✔ lazy components load once when visible');
    await page.evaluate(() => scrollTo(0, 0));

    await page.setInputFiles('#upload', { name: 'file.txt', mimeType: 'text/plain', buffer: Buffer.alloc(128 * 1024, 'x') });
    await page.waitForFunction(() => Live.find('main').data.Upload === 'uploaded-token');
    assert.equal(await page.evaluate(() => uploadEvents.some(e => e.name === 'progress' && e.progress === 100)), true);
    assert.equal(await page.evaluate(() => uploadEvents.some(e => e.name === 'finish')), true);
    uploadMode = 'hold';
    const uploadRequest = page.waitForRequest('**/_live/upload');
    await page.setInputFiles('#upload', { name: 'cancel.txt', mimeType: 'text/plain', buffer: Buffer.from('cancel') });
    await uploadRequest;
    await page.evaluate(() => Live.find('main').cancelUpload('Upload'));
    await page.waitForFunction(() => uploadEvents.some(e => e.name === 'cancel'));
    await heldUpload.abort();
    assert.equal(await page.evaluate(() => Live.find('main').data.Upload), 'uploaded-token');
    uploadMode = 'error';
    await page.setInputFiles('#upload', { name: 'large.txt', mimeType: 'text/plain', buffer: Buffer.from('rejected') });
    await page.waitForFunction(() => uploadEvents.some(e => e.name === 'error'));
    console.log('✔ upload progress, cancellation, and failure events');

    await page.fill('#search', 'first');
    await page.evaluate(() => Live.find('main').commit());
    assert.equal(new URL(page.url()).searchParams.get('q'), 'first');
    await page.fill('#search', 'second');
    await page.evaluate(() => Live.find('main').commit());
    await page.goBack();
    await page.waitForFunction(() => Live.find('main').data.Search === 'first');
    await page.goForward();
    await page.waitForFunction(() => Live.find('main').data.Search === 'second');
    console.log('✔ URL query state and browser history');

    await page.evaluate(() => {
      window.fragmentVisits = 0;
      document.addEventListener('live:navigating', () => window.fragmentVisits++);
    });
    await page.fill('#draft', 'unsaved');
    await page.press('#jump', 'Enter');
    await page.waitForURL('**#draft');
    assert.equal(await page.evaluate(() => fragmentVisits), 0);
    assert.equal(await page.evaluate(() => document.activeElement.id), 'draft');
    await page.goBack();
    assert.equal(new URL(page.url()).hash, '');
    await page.goForward();
    assert.equal(new URL(page.url()).hash, '#draft');
    assert.equal(await page.inputValue('#draft'), 'unsaved');
    assert.equal(await page.evaluate(() => fragmentVisits), 0);
    assert.equal(await page.evaluate(() => Live.find('main').data.Search), 'second');
    console.log('✔ fragment links and history preserve the current document and draft');

    await page.evaluate(() => { window.navigationMarker = 42; window.oldComponent = Live.find('main'); window.oldLive = Live; window.oldAlpine = Alpine; });
    await page.click('#next');
    await page.waitForFunction(() => document.title === 'two' && pageVisits === 2);
    assert.equal(await page.evaluate(() => navigationMarker), 42);
    assert.equal(await page.evaluate(() => oldComponent.destroyed), true);
    assert.equal(await page.evaluate(() => oldLive === Live && oldAlpine === Alpine), true);
    assert.equal(await page.locator('#entangled-text').textContent(), 'initial');
    await page.evaluate(() => Live.find('main').commit());
    assert.equal(calls.at(-1).token, 'token-two');
    await page.goBack();
    await page.waitForFunction(() => document.title === 'one' && pageVisits === 3);
    const events = await page.evaluate(() => hookEvents);
    assert.ok(events.includes('component.init:main') && events.includes('component.destroy:main'));
    assert.ok(events.includes('morph.updating:main') && events.includes('morph.updated:main'));
    console.log('✔ navigation preserves the document runtime, refreshes CSRF, and cleans up components');
    assert.deepEqual(errors, []);
  } finally {
    await browser.close();
  }
})().catch(e => { console.error(e); process.exitCode = 1; });
