// The panel shell in Chromium: theme switcher, sidebar (groups, desktop collapse, mobile drawer), user menu,
// custom page, chart filter, toasts and database notifications. Run against SampleApp like panel.e2e.js.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const base = process.env.BASE_URL ?? 'http://127.0.0.1:5077';
const serverLog = process.env.SERVER_LOG ?? 'server.log';

(async () => {
  const browser = await chromium.launch();
  try {
    const context = await browser.newContext({ viewport: { width: 1280, height: 850 } });
    const register = await context.request.get(base + '/register');
    const token = (await register.text()).match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
    const email = `shell-${Date.now()}@example.test`;
    await context.request.post(base + '/register', { form: {
      __RequestVerificationToken: token, Name: 'Shell Tester', Email: email, Password: 'preview-password-123', PasswordConfirmation: 'preview-password-123'
    } });
    const logBytes = fs.readFileSync(serverLog);
    const logText = logBytes.toString(logBytes[0] === 0xff && logBytes[1] === 0xfe ? 'utf16le' : 'utf8');
    const links = [...logText.matchAll(/https?:\/\/[^/\s]+(\/verify-email\/[^\s"<]+)/g)];
    await context.request.get(base + links.at(-1)[1].replace(/=3D/g, '=').replace(/&amp;/g, '&'));
    const page = await context.newPage();
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    const settle = () => page.evaluate(() => Promise.all(window.Live.all().map(component => component.chain)));
    await page.goto(base + '/admin');

    // Theme switcher: dark is applied to <html> and remembered.
    await page.getByLabel('User menu').click();
    await page.getByRole('button', { name: 'Enable dark theme' }).click();
    assert.ok(await page.evaluate(() => document.documentElement.classList.contains('dark')));
    await page.reload();
    assert.ok(await page.evaluate(() => document.documentElement.classList.contains('dark')), 'theme persists');
    await page.getByLabel('User menu').click();
    await page.getByRole('button', { name: 'Enable light theme' }).click();
    assert.ok(!await page.evaluate(() => document.documentElement.classList.contains('dark')));
    await page.mouse.click(700, 500);
    assert.ok(!await page.getByRole('button', { name: 'Enable light theme' }).isVisible(), 'user menu closes on outside click');

    // Collapsible groups: Help starts collapsed, opens on click and stays open after a reload.
    const nav = page.getByRole('navigation', { name: 'Panel navigation' });
    assert.ok(!await nav.getByRole('link', { name: 'Notifications' }).isVisible());
    await nav.getByRole('button', { name: 'Help' }).click();
    assert.ok(await nav.getByRole('link', { name: 'Notifications' }).isVisible());
    await page.reload();
    assert.ok(await nav.getByRole('link', { name: 'Notifications' }).isVisible(), 'group state persists');

    // Desktop collapse to icons.
    await page.getByRole('button', { name: 'Collapse sidebar' }).click();
    assert.ok((await page.locator('.fi-sidebar').boundingBox()).width < 100);
    await page.getByRole('button', { name: 'Collapse sidebar' }).click();
    assert.ok((await page.locator('.fi-sidebar').boundingBox()).width > 200);

    // Custom page with a filtered chart widget.
    await nav.getByRole('link', { name: 'Reports' }).click();
    await page.waitForURL('**/admin/reports');
    assert.equal(await page.getByRole('heading', { level: 1 }).textContent(), 'Reports');
    await page.waitForFunction(() => window.Chart && document.querySelector('.fi-wi-chart canvas') && Chart.getChart(document.querySelector('.fi-wi-chart canvas')));
    await page.getByLabel('Filter Posts created').selectOption('month');
    await page.waitForFunction(() => Chart.getChart(document.querySelector('.fi-wi-chart canvas'))?.data.labels.length === 30);

    // A database notification: toast at once, bell badge, slide-over, mark all as read.
    await page.getByRole('button', { name: 'Send report notification' }).click();
    await page.getByRole('status').filter({ hasText: 'Report sent' }).waitFor();
    await page.getByRole('button', { name: 'Notifications (1 unread)' }).waitFor();
    await page.getByRole('button', { name: 'Notifications (1 unread)' }).click();
    const slideOver = page.getByRole('dialog', { name: /Notifications/ });
    await slideOver.getByText('Your report is ready').waitFor();
    await slideOver.getByRole('button', { name: 'Mark all as read' }).click();
    await page.getByRole('button', { name: 'Notifications', exact: true }).waitFor();
    await settle();
    assert.ok(await slideOver.isVisible(), 'slide-over stays open while its content updates');
    await page.keyboard.press('Escape');
    assert.ok(!await slideOver.isVisible());

    // Toasts close themselves.
    await page.getByRole('status').filter({ hasText: 'Report sent' }).waitFor({ state: 'detached', timeout: 10000 });

    // Mobile: the sidebar is a drawer.
    await page.setViewportSize({ width: 390, height: 844 });
    await page.waitForFunction(() => getComputedStyle(document.querySelector('.fi-sidebar')).visibility === 'hidden');
    assert.ok(!await nav.getByRole('link', { name: 'Posts', exact: true }).isVisible());
    await page.getByRole('button', { name: 'Open sidebar' }).click();
    await nav.getByRole('link', { name: 'Posts', exact: true }).waitFor();
    assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
    await page.getByRole('button', { name: 'Close sidebar' }).click();
    await page.waitForFunction(() => getComputedStyle(document.querySelector('.fi-sidebar')).visibility === 'hidden');

    assert.deepEqual(errors, []);
    console.log('Panel shell browser: theme, navigation groups, sidebar collapse and drawer, user menu, custom page, chart filter, toasts and database notifications passed.');
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
