const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const path = require('node:path');

(async () => {
  const browser = await chromium.launch();
  try {
    for (const csp of [false, true]) for (const esm of [false, true]) {
      const name = ['live', csp && 'csp', esm && 'esm', 'js'].filter(Boolean).join('.');
      const page = await browser.newPage();
      const errors = [];
      page.on('pageerror', error => errors.push(error.message));
      await page.route('http://live.test/**', route => {
        if (route.request().url().endsWith(name)) return route.fulfill({
          contentType: 'application/javascript', path: path.join(__dirname, '../../src/DotBlaze/Live/Assets', name),
        });
        return route.fulfill({
          contentType: 'text/html',
          headers: csp ? { 'Content-Security-Policy': "script-src 'self'" } : {},
          body: `<script ${esm ? 'type="module"' : 'defer'} src="/_live/${name}"></script>
            <section live:id="test" live:snapshot='{"data":{"Count":2},"memo":{}}' live:checksum="test">
              <span live:text="Count + 1"></span><i x-data="{ value: 4 }" x-text="value"></i>
              <input x-data x-mask="999-999">
              <button live:click="Save(3, 'ok')">Save</button></section>`,
        });
      });
      await page.goto('http://live.test/');
      assert.equal(await page.locator('span').textContent(), '3', name);
      assert.equal(await page.locator('i').textContent(), '4', name);
      await page.locator('input').fill('123456');
      assert.equal(await page.locator('input').inputValue(), '123-456', name);
      assert.equal(await page.evaluate(() => typeof window.morphdom), 'function', name);
      if (esm) assert.ok(await page.evaluate(async url => {
        const module = await import(url);
        return module.Live === window.Live && module.Alpine === window.Alpine;
      }, '/_live/' + name));
      await page.evaluate(() => { Live.find('test').commit = calls => { window.calls = calls; }; });
      await page.locator('button').click();
      assert.deepEqual(await page.evaluate(() => window.calls), [{ method: 'Save', params: [3, 'ok'] }]);
      assert.deepEqual(errors, []);
      console.log(name + ' passed');
      await page.close();
    }
  } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
