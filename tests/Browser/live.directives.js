// New directives and effects against deterministic browser fixtures; no application server.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const assets = path.join(__dirname, '../../src/DotBlaze/Live/Assets');
const runtime = ['morphdom.min.js', 'live.js', 'navigate.js'].map(f => fs.readFileSync(path.join(assets, f), 'utf8')).join('\n');
const alpine = fs.readFileSync(path.join(__dirname, '../../samples/SampleApp/wwwroot/build/alpine.js'), 'utf8');
const attr = value => JSON.stringify(value).replaceAll('&', '&amp;').replaceAll('"', '&quot;');
const data = { Name: '<b>safe</b>', Open: true, Count: 0, Url: 'javascript:alert(1)' };
const body = `
  <span id="text" live:text="Name"></span>
  <button id="bound" live:bind:title="Name" live:bind="({disabled: !Open, 'data-count': Count})">Bound</button>
  <a id="unsafe" live:bind:href="Url">Unsafe</a>
  <p id="shown" live:show="Open" live:transition.opacity.20ms>Visible</p>
  <span id="once" live:init="Mounted"></span>
  <div id="intersect" live:intersect.once.half="Entered" live:intersect.leave.full="Left"></div>
  <div x-data="{ local: 'scope kept' }"><template id="teleport" live:teleport="#portal"><div id="teleported">
    <span id="scope" x-text="local"></span><button id="tele-button" live:click="Increment" live:ref="remote">Remote</button>
    <input id="tele-input" live:model="Name"><span id="tele-text" live:text="Name"></span>
    <span id="refs" x-text="$live.$refs.remote.textContent"></span>
  </div></template></div>
  <div id="replace" live:replace><input value="initial"></div>
  <div id="replace-self" live:replace.self><span>initial</span></div>
  <ul id="sort" live:sort="Reorder"><li live:sort:item="a"><button live:sort:handle>A</button></li><li live:sort:item="b"><button live:sort:handle>B</button></li><li live:sort:item="c"><button live:sort:handle>C</button></li></ul>
  <div id="stream" live:stream="answer">initial</div><div id="replace-stream" live:stream.replace="latest"></div>
  <div id="leave" live:transition.20ms>leave</div>
`;
const main = (initial = true, content = body) => `<section live:id="main" ${initial ? `live:snapshot="${attr({data, memo: {}})}" live:checksum="test"` : ''}>${content}</section>`;
const html = () => `<!doctype html><html><head><script defer src="/_live/live.js"></script><script defer src="/alpine.js"></script></head><body>
  <a id="prefix" href="/one" live:current="active selected">One</a><a id="exact" href="/one" live:current.exact="active">Exact</a><a id="other-link" href="/on" live:current="active">Other</a><a id="next" href="/two" live:navigate>Next</a>
  <div id="portal"></div>${main()}<section live:id="other" live:snapshot='{"data":{},"memo":{}}' live:checksum="test"></section>
</body></html>`;
(async () => {
  const browser = await chromium.launch();
  try {
    const page = await browser.newPage();
    const errors = [], calls = [];
    page.on('pageerror', e => { errors.push(e.message); console.error('PAGE ERROR', e.message); });
    await page.addInitScript(() => {
      window.intersections = [];
      window.IntersectionObserver = class {
        constructor(callback, options) { this.callback = callback; this.options = options; intersections.push(this); }
        observe(el) { this.el = el; }
        disconnect() { this.disconnected = true; }
        emit(visible, ratio) { if (!this.disconnected) this.callback([{ target: this.el, isIntersecting: visible, intersectionRatio: ratio }]); }
      };
      window.liveErrors = [];
      window.addEventListener('live:error', e => liveErrors.push(e.detail.status));
    });
    await page.route('http://live.test/**', route => {
      const request = route.request(), url = new URL(request.url());
      if (url.pathname === '/_live/live.js') return route.fulfill({ contentType: 'application/javascript', body: runtime });
      if (url.pathname === '/alpine.js') return route.fulfill({ contentType: 'application/javascript', body: alpine });
      if (url.pathname.startsWith('/_live/')) {
        const payload = request.postDataJSON();
        calls.push({ path: url.pathname, payload, accept: request.headers().accept });
        const result = input => {
          const snapshot = JSON.parse(input.snapshot);
          Object.assign(snapshot.data, input.updates);
          if (input.calls?.some(c => c.method === 'Increment')) snapshot.data.Count++;
          return { snapshot: JSON.stringify(snapshot), checksum: 'test', effects: {} };
        };
        if (payload.components) return route.fulfill({ json: { components: payload.components.map(p => ({ status: 200, body: JSON.stringify(result(p)) })) } });
        return route.fulfill({ json: result(payload) });
      }
      return route.fulfill({ contentType: 'text/html', body: html() });
    });
    await page.goto('http://live.test/one/child');
    await page.waitForFunction(() => window.Alpine && document.getElementById('scope').textContent === 'scope kept');
    await page.evaluate(() => Live.find('main').chain);
    assert.equal(await page.locator('#text').innerHTML(), '&lt;b&gt;safe&lt;/b&gt;');
    assert.equal(await page.locator('#bound').getAttribute('title'), data.Name);
    assert.equal(await page.locator('#unsafe').getAttribute('href'), null);
    assert.equal(await page.locator('#prefix').getAttribute('class'), 'active selected');
    assert.equal(await page.locator('#exact').getAttribute('class'), null);
    assert.equal(await page.locator('#other-link').getAttribute('class'), null);
    assert.equal(await page.locator('#refs').textContent(), 'Remote');
    await page.evaluate(() => { history.replaceState(history.state, '', '/one'); window.dispatchEvent(new PopStateEvent('popstate', { state: history.state })); });
    assert.equal(await page.locator('#exact').getAttribute('class'), 'active');
    await page.evaluate(() => { history.replaceState(history.state, '', '/one/child'); window.dispatchEvent(new PopStateEvent('popstate', { state: history.state })); });
    assert.equal(calls.filter(r => r.payload.calls?.some(c => c.method === 'Mounted')).length, 1);
    await page.evaluate(() => { const c = Live.find('main'); c.set('Open', false); c.set('Count', 7); });
    await page.waitForFunction(() => document.getElementById('shown').style.display === 'none');
    assert.equal(await page.isDisabled('#bound'), true);
    assert.equal(await page.locator('#bound').getAttribute('data-count'), '7');
    await page.evaluate(content => Live.find('main').morph(content), main(false));
    assert.equal(await page.isVisible('#shown'), false, 'hidden state survives a server morph');
    await page.evaluate(() => { const c = Live.find('main'); c.set('Open', true); c.set('Open', false); c.set('Open', true); });
    await page.waitForFunction(() => document.getElementById('shown').style.display !== 'none');
    await page.click('#tele-button');
    await page.waitForFunction(() => Live.find('main').data.Count === 8);
    await page.fill('#tele-input', 'teleport edit');
    assert.equal(await page.locator('#text').textContent(), 'teleport edit');
    assert.equal(await page.locator('#tele-text').textContent(), 'teleport edit');
    console.log('✔ safe text/attribute binding, show transitions, current links, refs and teleport state/events/Alpine');

    await page.evaluate(() => {
      const enter = intersections.find(o => o.options.threshold === .5), leave = intersections.find(o => o.options.threshold === 1);
      enter.emit(true, .25); enter.emit(true, .5); enter.emit(false, 0); enter.emit(true, 1);
      leave.emit(false, 0); leave.emit(true, 1); leave.emit(false, 0);
      return Live.find('main').chain;
    });
    assert.equal(calls.filter(r => r.payload.calls?.some(c => c.method === 'Entered')).length, 1);
    assert.equal(calls.filter(r => r.payload.calls?.some(c => c.method === 'Left')).length, 1);
    const identities = await page.evaluate(content => {
      const c = Live.find('main'), replace = document.getElementById('replace'), input = replace.firstElementChild, self = document.getElementById('replace-self'), teleport = document.getElementById('teleported');
      c.morph(content);
      return { replace: replace === document.getElementById('replace'), child: input !== replace.firstElementChild, self: self !== document.getElementById('replace-self'), teleport: teleport === document.getElementById('teleported') };
    }, main(false));
    assert.deepEqual(identities, { replace: true, child: true, self: true, teleport: true });
    await page.evaluate(() => Live.find('main').chain);
    assert.equal(calls.filter(r => r.payload.calls?.some(c => c.method === 'Mounted')).length, 1);
    await page.focus('[live\\:sort\\:item="a"] button');
    await page.keyboard.press('ArrowDown');
    await page.evaluate(() => Live.find('main').chain);
    assert.deepEqual(calls.at(-1).payload.calls[0], { method: 'Reorder', params: ['a', 1] });
    await page.locator('[live\\:sort\\:item="a"] button').dragTo(page.locator('[live\\:sort\\:item="c"] button'));
    await page.evaluate(() => Live.find('main').chain);
    assert.deepEqual(calls.at(-1).payload.calls[0], { method: 'Reorder', params: ['a', 2] });
    console.log('✔ once-per-mount init/intersect thresholds, replacement identity and keyboard/native sorting');

    const streamResult = await page.evaluate(async content => {
      const c = Live.find('main'), original = window.fetch;
      const encoder = new TextEncoder();
      let controller;
      window.fetch = async () => new Response(new ReadableStream({ start(value) { controller = value; } }), { headers: { 'Content-Type': 'application/x-ndjson' } });
      const promise = c.commit();
      while (!controller) await new Promise(resolve => setTimeout(resolve, 0));
      const emit = value => controller.enqueue(encoder.encode(JSON.stringify(value) + '\n'));
      const firstFrame = encoder.encode(JSON.stringify({ stream: { target: 'answer', content: '<b>safe</b>😺', replace: true, html: false } }) + '\n');
      const split = firstFrame.indexOf(0xf0) + 2;
      controller.enqueue(firstFrame.slice(0, split));
      controller.enqueue(firstFrame.slice(split));
      while (!document.getElementById('stream').textContent.includes('😺')) await new Promise(resolve => setTimeout(resolve, 0));
      const incremental = document.getElementById('stream').innerHTML;
      emit({ stream: { target: 'answer', content: '<b>HTML</b>', html: true } });
      emit({ stream: { target: 'latest', content: 'first' } });
      emit({ stream: { target: 'latest', content: 'last' } });
      emit({ result: { snapshot: c.snapshot, checksum: c.checksum, html: content } });
      controller.close();
      await promise;
      const preserved = document.getElementById('stream').innerHTML, latest = document.getElementById('replace-stream').textContent;
      window.fetch = async () => new Response(JSON.stringify({ html: content, effects: { streams: [{ target: 'answer', content: 'fallback', replace: true }] } }), { headers: { 'Content-Type': 'application/json' } });
      await c.commit();
      const fallback = document.getElementById('stream').textContent;
      c.set('Name', 'retain on error');
      window.fetch = async () => new Response('{"error":{"message":"bad stream","status":422}}\n', { headers: { 'Content-Type': 'application/x-ndjson' } });
      await c.commit();
      const retained = c.get('Name');
      window.fetch = async () => new Response('{"stream":{"target":"answer","content":"unfinished"}}', { headers: { 'Content-Type': 'application/x-ndjson' } });
      await c.commit();
      window.fetch = original;
      return { incremental, preserved, latest, fallback, retained, errors: liveErrors };
    }, main(false));
    assert.deepEqual(streamResult, { incremental: '&lt;b&gt;safe&lt;/b&gt;😺', preserved: '&lt;b&gt;safe&lt;/b&gt;😺<b>HTML</b>', latest: 'last', fallback: 'fallback', retained: 'retain on error', errors: [422, 0] });
    const before = calls.length;
    await page.evaluate(() => Promise.all([Live.find('main').commit(), Live.find('other').commit()]));
    assert.equal(calls.length, before + 2);
    assert.ok(calls.slice(before).every(c => c.path === '/_live/update' && c.accept === 'application/x-ndjson'));
    console.log('✔ incremental stream text/HTML, final morph preservation, fallback frames, errors and isolated requests');

    const downloads = await page.evaluate(async () => {
      const original = fetch, create = URL.createObjectURL, revoke = URL.revokeObjectURL, click = HTMLAnchorElement.prototype.click;
      const captured = {};
      URL.createObjectURL = blob => { captured.blob = blob; return 'blob:test'; };
      URL.revokeObjectURL = url => captured.revoked = url;
      HTMLAnchorElement.prototype.click = function () { captured.name = this.download; captured.connected = this.isConnected; };
      window.fetch = async () => new Response(JSON.stringify({ effects: { download: { name: 'export.txt', contentType: 'text/plain', content: btoa('export') } } }));
      await Live.find('main').commit();
      await new Promise(resolve => setTimeout(resolve, 10));
      Object.assign(captured, { content: await captured.blob.text(), type: captured.blob.type, removed: !document.querySelector('a[download]') });
      delete captured.blob;
      window.fetch = original; URL.createObjectURL = create; URL.revokeObjectURL = revoke; HTMLAnchorElement.prototype.click = click;
      return captured;
    });
    assert.deepEqual(downloads, { name: 'export.txt', connected: true, revoked: 'blob:test', content: 'export', type: 'text/plain', removed: true });
    console.log('✔ base64 downloads create correct blobs and release object URLs');

    await page.evaluate(() => {
      const c = Live.find('main');
      document.getElementById('once').remove();
      document.getElementById('intersect').remove();
      document.getElementById('teleport').remove();
      c.refresh();
    });
    assert.equal(await page.locator('#teleported').count(), 0);
    assert.equal(await page.evaluate(() => Live.find('main').refs.remote === undefined && intersections.every(o => o.disconnected)), true);
    await page.evaluate(content => Live.find('main').morph(content), main(false));
    await page.evaluate(() => Live.find('main').chain);
    assert.equal(calls.filter(r => r.payload.calls?.some(c => c.method === 'Mounted')).length, 2);
    await page.evaluate(content => Live.find('main').morph(content), main(false, body.replace('<div id="leave" live:transition.20ms>leave</div>', '')));
    await page.waitForFunction(() => !document.getElementById('leave'));
    await page.evaluate(() => window.oldComponent = Live.find('main'));
    await page.click('#next');
    await page.waitForFunction(() => location.pathname === '/two' && Live.find('main') !== oldComponent);
    assert.equal(await page.locator('#teleported').count(), 1);
    assert.equal(await page.evaluate(() => oldComponent.destroyed && oldComponent.mounts.size === 0 && oldComponent.teleports.size === 0), true);
    console.log('✔ element removal/remount, transition leave and navigation cleanup');

    const css = await page.evaluate(() => {
      document.body.insertAdjacentHTML('beforeend', `<section live:id="a"><style>@scope ([live\\:id="a"]) to ([live\\:id]) { :scope {border-top:3px solid red} .label {color:rgb(255,0,0)} }</style><span id="own-label" class="label">own</span><section live:id="nested"><span id="nested-label" class="label">nested</span></section></section><span id="outside-label" class="label">outside</span>`);
      return { root: getComputedStyle(document.querySelector('[live\\:id="a"]')).borderTopWidth, own: getComputedStyle(document.getElementById('own-label')).color, nested: getComputedStyle(document.getElementById('nested-label')).color, outside: getComputedStyle(document.getElementById('outside-label')).color };
    });
    assert.deepEqual(css, { root: '3px', own: 'rgb(255, 0, 0)', nested: 'rgb(0, 0, 0)', outside: 'rgb(0, 0, 0)' });
    console.log('✔ scoped component CSS excludes sibling and nested component rules');

    const replacement = await page.evaluate(() => {
      const c = Live.find('main');
      const nested = id => `<section live:id="${id}" live:snapshot='{"data":{},"memo":{}}' live:checksum="test"><span live:ref="child">child</span></section>`;
      c.morph(`<section live:id="main"><div id="children" live:replace>${nested('replace-child')}</div><div id="self-nested" live:replace.self>${nested('self-child')}</div></section>`);
      const first = Live.find('replace-child'), second = Live.find('self-child');
      c.morph('<section live:id="main"><div id="children" live:replace>new</div><div id="self-nested" live:replace.self>new</div></section>');
      const cleaned = first.destroyed && second.destroyed && !Live.find('replace-child') && !Live.find('self-child');
      c.morph('<section live:id="main"><div id="identical" live:replace><input value="same"></div></section>');
      const identical = document.querySelector('#identical input');
      c.morph('<section live:id="main"><div id="identical" live:replace><input value="same"></div></section>');
      const replacedIdentical = identical !== document.querySelector('#identical input');
      c.el.setAttribute('live:replace.self', '');
      const old = c.el;
      c.morph('<section live:id="main"><p id="new-root">new root</p></section>');
      return { cleaned, replacedIdentical, root: c.el !== old && c.el.isConnected && !c.destroyed && Live.find('main') === c };
    });
    assert.deepEqual(replacement, { cleaned: true, replacedIdentical: true, root: true });
    const cancelled = await page.evaluate(async () => {
      const c = Live.find('main'), original = fetch;
      let started = false, cancelled = false;
      window.fetch = async () => new Response(new ReadableStream({ start() { started = true; }, cancel() { cancelled = true; } }), { headers: { 'Content-Type': 'application/x-ndjson' } });
      const pending = c.commit();
      while (!started) await new Promise(resolve => setTimeout(resolve, 0));
      c.destroy();
      await pending;
      window.fetch = original;
      return cancelled;
    });
    assert.equal(cancelled, true);
    console.log('✔ replacements destroy nested components, replace.self supports roots, and destroy cancels stream readers');
    assert.deepEqual(errors, []);
  } finally { await browser.close(); }
})().catch(e => { console.error(e); process.exitCode = 1; });
