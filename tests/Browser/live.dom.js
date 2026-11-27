// DOM morphing regressions; uses the shipped scripts without a running app.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const path = require('node:path');

(async () => {
  const browser = await chromium.launch();
  try {
    const page = await browser.newPage();
    await page.setContent(`
      <section live:id="test" live:snapshot='{"data":{},"memo":{}}' live:checksum="test">
        <div id="ignored" live:ignore class="server"><input value="original"></div>
        <div id="self" live:ignore.self class="server" data-removed="original"><span>original</span></div>
        <p id="normal">original</p>
      </section>
    `);
    const assets = path.join(__dirname, '../../src/DotBlaze/Live/Assets');
    await page.addScriptTag({ path: path.join(assets, 'morphdom.min.js') });
    await page.addScriptTag({ path: path.join(assets, 'live.js') });

    const result = await page.evaluate(() => {
      const component = Live.find('test');
      const ignored = document.getElementById('ignored');
      const input = ignored.querySelector('input');
      input.value = 'widget value';
      ignored.className = 'widget';
      ignored.insertAdjacentHTML('beforeend', '<span id="widget">widget content</span>');
      const widget = document.getElementById('widget');
      const self = document.getElementById('self');
      self.className = 'open';
      self.setAttribute('data-client', 'keep');
      self.removeAttribute('data-removed');

      component.morph(`
        <section live:id="test">
          <div id="ignored" live:ignore class="updated" data-server="new"><input value="updated"><b>server content</b></div>
          <div id="self" live:ignore.self class="closed" data-server="new" data-removed="updated"><span>updated</span><b>new child</b></div>
          <p id="normal">updated</p>
        </section>
      `);

      return {
        ignored: {
          sameElement: document.getElementById('ignored') === ignored,
          sameInput: ignored.querySelector('input') === input,
          sameWidget: document.getElementById('widget') === widget,
          className: ignored.className, value: input.value,
          serverAttribute: ignored.hasAttribute('data-server'), serverChild: !!ignored.querySelector('b'),
        },
        self: {
          sameElement: document.getElementById('self') === self,
          className: self.className, clientAttribute: self.getAttribute('data-client'),
          serverAttribute: self.hasAttribute('data-server'), removedAttribute: self.hasAttribute('data-removed'),
          child: self.querySelector('span').textContent, newChild: self.querySelector('b')?.textContent,
        },
        normal: document.getElementById('normal').textContent,
      };
    });
    assert.deepEqual(result, {
      ignored: { sameElement: true, sameInput: true, sameWidget: true, className: 'widget', value: 'widget value', serverAttribute: false, serverChild: false },
      self: { sameElement: true, className: 'open', clientAttribute: 'keep', serverAttribute: false, removedAttribute: false, child: 'updated', newChild: 'new child' },
      normal: 'updated',
    });
    console.log('✔ live:ignore preserves widget DOM; live:ignore.self updates children only');

    const keyed = await page.evaluate(() => {
      const c = Live.find('test');
      c.morph('<section live:id="test"><div live:key="a"><input></div><div live:key="b"><input></div></section>');
      const a = c.el.children[0], b = c.el.children[1];
      a.widgetState = 'a';
      b.widgetState = 'b';
      c.morph('<section live:id="test"><div live:key="b"><input></div><div live:key="a"><input></div><div live:key="c">new</div></section>');
      const reordered = c.el.children[0] === b && c.el.children[1] === a;
      c.morph('<section live:id="test"><div live:key="a"><input></div><div live:key="c">new</div></section>');
      return { reordered, retained: c.el.children[0] === a, state: c.el.children[0].widgetState, removed: !b.isConnected };
    });
    assert.deepEqual(keyed, { reordered: true, retained: true, state: 'a', removed: true });
    console.log('✔ live:key keeps element identity through reordering and removal');

    const islands = await page.evaluate(() => {
      const c = Live.find('test');
      c.morph(`<section live:id="test"><div live:key="row">parent</div><aside live:id="nested" live:key="child-root" live:snapshot='{"data":{"Count":2},"memo":{}}' live:checksum="test"><div live:key="row">child</div></aside></section>`);
      const child = Live.find('nested'), row = child.el.firstElementChild, parentRow = c.el.firstElementChild;
      c.morph('<section live:id="test"><aside live:id="nested"></aside><div live:key="row">updated parent</div></section>');
      return { sameChild: Live.find('nested') === child, sameRow: child.el.firstElementChild === row, sameParentRow: c.el.lastElementChild === parentRow, count: child.data.Count };
    });
    assert.deepEqual(islands, { sameChild: true, sameRow: true, sameParentRow: true, count: 2 });
    console.log('✔ DOM keys are scoped to components and child roots keep their identity');

    const root = await page.evaluate(() => {
      const component = Live.find('test');
      component.el.setAttribute('live:ignore.self', '');
      component.el.className = 'client';
      component.morph('<section live:id="test" class="server"><p>root child updated</p></section>');
      const self = { className: component.el.className, text: component.el.textContent, removed: !document.getElementById('ignored') };
      component.el.setAttribute('live:ignore', '');
      component.morph('<section live:id="test" class="server"><p>replaced</p></section>');
      return { self, ignored: { className: component.el.className, text: component.el.textContent } };
    });
    assert.deepEqual(root, {
      self: { className: 'client', text: 'root child updated', removed: true },
      ignored: { className: 'client', text: 'root child updated' },
    });
    console.log('✔ ignore works on component roots; removed ignored elements are discarded');
  } finally {
    await browser.close();
  }
})().catch(e => { console.error(e); process.exitCode = 1; });
