const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const base = process.env.BASE_URL || 'http://127.0.0.1:5077';

(async () => {
  const browser = await chromium.launch();
  try {
    for (const [width, colorScheme] of [[1280, 'light'], [375, 'dark']]) {
      const page = await browser.newPage({ viewport: { width, height: 800 }, colorScheme });
      const errors = [];
      page.on('pageerror', e => errors.push(e.message));
      await page.goto(base + '/admin');
      assert.equal(new URL(page.url()).pathname, '/admin/login');
      await page.getByRole('textbox', { name: /Email address/ }).fill(`guest-${Date.now()}@example.test`);
      await page.getByLabel(/^Password/).fill('example');
      await page.getByRole('button', { name: 'Show password' }).click();
      assert.equal(await page.locator('#login-password').getAttribute('type'), 'text');
      assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true);
      assert.equal(await page.evaluate(() => document.documentElement.classList.contains('dark')), colorScheme === 'dark');
      await page.getByRole('button', { name: 'Sign in' }).click();
      await page.getByRole('alert').waitFor();
      assert.equal(await page.getByLabel(/^Password/).inputValue(), '');
      assert.deepEqual(errors, []);
      await page.close();
    }
    console.log('Panel login passed on desktop and mobile.');
  } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
