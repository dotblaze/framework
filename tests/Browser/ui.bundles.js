const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const path = require('node:path');

(async () => {
  const browser = await chromium.launch();
  try {
    for (const pkg of ['UI', 'Panel']) {
      for (const format of ['bundle', 'esm']) {
        const file = pkg.toLowerCase() + '.' + format + '.js';
        const page = await browser.newPage();
        const errors = [], scripts = [];
        page.on('pageerror', error => errors.push(error.message));
        await page.route('http://bundle.test/**', route => {
          const url = new URL(route.request().url());
          if (url.pathname === '/') return route.fulfill({
            contentType: 'text/html; charset=utf-8',
            body: `<script ${format === 'esm' ? 'type="module"' : 'defer'} src="/${file}"></script>
              <button data-ui-toast-show="notice">Show</button><div id="notice" data-ui-toast hidden><span>Saved</span></div>`,
          });
          scripts.push(url.pathname);
          if (url.pathname !== '/' + file) return route.abort();
          return route.fulfill({ contentType: 'text/javascript', path: path.join(__dirname, '../../src/DotBlaze.' + pkg, 'assets', file) });
        });
        await page.goto('http://bundle.test/');
        await page.getByRole('button', { name: 'Show' }).click();
        assert.deepEqual(errors, [], file);
        assert.equal(await page.locator('#notice').isVisible(), true, file);
        const names = ['DotBlazeUI', 'DotBlazeWidgets', 'DotBlazeCombobox'];
        if (pkg === 'Panel') names.push('FilamentPanel', 'DotBlazeForms', 'PanelNotifications');
        assert.ok(await page.evaluate(async ({ names, file, format }) => {
          const api = format === 'esm' ? await import('/' + file) : window;
          return names.every(name => api[name] && api[name] === window[name]);
        }, { names, file, format }), file);
        assert.deepEqual(scripts, ['/' + file], file);
        await page.close();
        console.log(file + ' passed');
      }
    }
  } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
