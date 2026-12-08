// Generate docs/images/panel/*.png (light + "-dark") from the real SampleApp panel.
// `npm run screenshots:panel` starts an isolated SampleApp; BASE_URL (and SERVER_LOG) reuse a running one.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const net = require('node:net');
const { spawn, spawnSync } = require('node:child_process');
const { once } = require('node:events');
const root = path.resolve(__dirname, '../..');
const app = path.join(root, 'samples/SampleApp');
const output = path.join(root, 'docs/images/panel');

function run(command, args, cwd = app, env = process.env) {
  const result = spawnSync(command, args, { cwd, env, stdio: 'inherit' });
  if (result.error) throw result.error;
  if (result.status !== 0) throw new Error(`${command} failed (${result.status})`);
}
async function availablePort() {
  const listener = net.createServer();
  listener.listen(0, '127.0.0.1');
  await once(listener, 'listening');
  const port = listener.address().port;
  await new Promise(resolve => listener.close(resolve));
  return port;
}

(async () => {
  let server, browser, temp, serverLog = process.env.SERVER_LOG;
  try {
    let base = process.env.BASE_URL;
    if (!base) {
      temp = fs.mkdtempSync(path.join(os.tmpdir(), 'dotblaze-panel-screenshots-'));
      base = `http://127.0.0.1:${await availablePort()}`;
      const env = { ...process.env, APP_ENV: 'Testing', ASPNETCORE_ENVIRONMENT: 'Testing', ASPNETCORE_URLS: base,
        APP_URL: base, app__url: base, database__default: 'sqlite',
        database__connections__sqlite__database: path.join(temp, 'app.db'),
        session__driver: 'memory', queue__default: 'sync', mail__default: 'log',
        app__keys_path: path.join(temp, 'keys'),
        filesystems__disks__local__root: path.join(temp, 'private'),
        filesystems__disks__public__root: path.join(temp, 'public') };
      run(process.platform === 'win32' ? 'cmd.exe' : 'npm', process.platform === 'win32' ? ['/c', 'npm run build'] : ['run', 'build']);
      run('dotnet', ['build', '--verbosity', 'quiet'], app, env);
      const dll = path.join(app, 'bin/Debug/net10.0/SampleApp.dll');
      run('dotnet', [dll, 'migrate'], app, env);
      serverLog = path.join(temp, 'server.log');
      const log = fs.openSync(serverLog, 'w');
      server = spawn('dotnet', [dll], { cwd: app, env, stdio: ['ignore', log, log] });
      let ready = false;
      for (let i = 0; i < 100; i++) {
        if (server.exitCode !== null) throw new Error(`SampleApp exited; see ${serverLog}`);
        try { if ((await fetch(`${base}/`, { signal: AbortSignal.timeout(1000) })).ok) { ready = true; break; } } catch {}
        await new Promise(resolve => setTimeout(resolve, 200));
      }
      if (!ready) throw new Error(`SampleApp did not become ready; see ${serverLog}`);
    }
    assert.ok(serverLog, 'SERVER_LOG must point at the running app\'s log so the verification email can be read');

    browser = await chromium.launch();
    const context = await browser.newContext({ viewport: { width: 1280, height: 800 }, deviceScaleFactor: 2,
      reducedMotion: 'reduce', locale: 'en-US' });
    const register = await context.request.get(base + '/register');
    const token = (await register.text()).match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
    const email = `screens-${Date.now()}@example.test`;
    assert.equal((await context.request.post(base + '/register', { form: { __RequestVerificationToken: token, Name: 'Panel demo', Email: email,
      Password: 'preview-password-123', PasswordConfirmation: 'preview-password-123' } })).status(), 200);
    const bytes = fs.readFileSync(serverLog);
    const text = bytes.toString(bytes[0] === 0xff && bytes[1] === 0xfe ? 'utf16le' : 'utf8');
    const links = [...text.matchAll(/https?:\/\/[^/\s]+(\/verify-email\/[^\s"<]+)/g)];
    assert.ok(links.length, 'verification email logged');
    assert.equal((await context.request.get(base + links.at(-1)[1].replace(/=3D/g, '=').replace(/&amp;/g, '&'))).status(), 200);

    const page = await context.newPage();
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    const settle = () => page.evaluate(() => Promise.all(window.Live.all().map(component => component.chain)));
    const live = action => Promise.all([
      page.waitForResponse(response => response.url().includes('/_live/update') && response.request().method() === 'POST'),
      action()
    ]).then(async ([response]) => { assert.equal(response.status(), 200); await response.finished(); await settle(); });
    const dialog = () => page.getByRole('dialog');
    const nav = () => page.getByRole('navigation', { name: 'Panel navigation' });
    fs.mkdirSync(output, { recursive: true });
    const taken = [];
    // One state, two themes: the page is captured as is, then again with .dark on <html>.
    const shot = async (name, { full = true, clip, locator } = {}) => {
      await page.mouse.move(0, 0);
      await page.evaluate(() => document.fonts.ready);
      // Grow the viewport instead of using fullPage so the sticky sidebar spans the whole page.
      const size = page.viewportSize();
      if (full) {
        await page.setViewportSize({ width: size.width, height: Math.max(size.height, await page.evaluate(() => document.documentElement.scrollHeight)) });
        await page.waitForTimeout(200);
      }
      for (const mode of ['light', 'dark']) {
        await page.emulateMedia({ colorScheme: mode });
        await page.evaluate(mode => document.documentElement.classList.toggle('dark', mode === 'dark'), mode);
        await page.waitForTimeout(150);
        const file = path.join(output, `${name}${mode === 'dark' ? '-dark' : ''}.png`);
        await (locator ?? page).screenshot({ path: file, animations: 'disabled', caret: 'hide', ...(clip ? { clip } : {}) });
      }
      if (full) await page.setViewportSize(size);
      await page.evaluate(() => document.documentElement.classList.remove('dark'));
      await page.emulateMedia({ colorScheme: 'light' });
      taken.push(name);
    };
    const go = async url => { await page.goto(base + url); await page.evaluate(() => document.fonts.ready); };

    if (process.argv.includes('--themes-only')) {
      await captureThemes();
      assert.deepEqual(errors, []);
      console.log(`Saved ${taken.length * 2} theme screenshots`);
      return;
    }

    await go('/admin/profile/mfa');
    await page.getByRole('heading', { name: 'Multi-factor authentication' }).waitFor();
    await shot('mfa-profile', { full: false });
    await go('/admin/form-showcase/create');
    await page.getByRole('textbox', { name: 'Email', exact: true }).fill('writer@example.test');
    const fieldExamples = ['Email', 'Description', 'Category', 'IsFeatured', 'IsActive', 'Features',
      'Plan', 'Status', 'PublishAt', 'Cover', 'Content', 'Notes', 'Snippet', 'Tags', 'Meta',
      'Links', 'Blocks', 'Color', 'Rating', 'Stars'];
    for (const name of fieldExamples) {
      const locator = page.locator(`[data-field="${name}"]`).first();
      await shot('field-' + name.toLowerCase(), { full: false, locator });
    }
    async function captureInfolist(overview) {
      await go('/admin/schema-demos/create');
      await page.getByLabel('Name').fill('Showcase record');
      await page.getByLabel('Email').fill('showcase@example.test');
      await shot('schema-callout', { full: false, locator: page.locator('.fi-callout').first() });
      await page.getByLabel('Price').fill('149');
      await page.getByRole('tablist', { name: 'Options' }).getByRole('tab', { name: /Details/ }).click();
      await page.getByLabel('Bio').fill('**Bold** bio with *markdown*.');
      await page.getByLabel('Tags').fill('alpha, beta, gamma');
      await page.getByLabel('Color').fill('#10b981');
      await page.getByLabel('Settings').fill('{"theme":"dark","beta":true}');
      await page.getByLabel('Payload').fill('{"currency":"USD","budget":149}');
      await page.getByLabel('Milestones').fill('[{"Title":"Kickoff","Date":"2026-01-05","Done":true},{"Title":"Launch","Date":"2026-06-01","Done":false}]');
      await page.getByRole('button', { name: 'Create record' }).first().click();
      await page.waitForURL('**/admin/schema-demos');
      await page.getByRole('row').filter({ hasText: 'Showcase record' }).first().getByRole('link', { name: 'View', exact: true }).click();
      if (overview) await shot('infolist');
      for (const kind of ['text', 'icon', 'image', 'color', 'progress']) {
        await shot('entry-' + kind, { full: false, locator: page.locator('.fi-in-entry-' + kind + ':visible').first() });
      }
      await shot('schema-empty-state', { full: false, locator: page.locator('.fi-empty-state').first() });
      await page.getByRole('tablist', { name: 'Record' }).getByRole('tab', { name: /Data/ }).click();
      for (const kind of ['code', 'key-value', 'repeatable']) {
        await shot('entry-' + kind, { full: false, locator: page.locator('.fi-in-entry-' + kind + ':visible').first() });
      }
    }

    async function captureColumns() {
      for (const name of ['Name', 'InStock', 'Image', 'Color', 'Status', 'IsVisible', 'Stock', 'IsFeatured']) {
        const locator = page.locator(`td[data-column="${name}"]`).first();
        await shot('column-' + name.toLowerCase(), { full: false, locator });
      }
    }

    // Built-in themes (Panel.Theme(PanelTheme.X)): applied in the page so the sample app keeps its Default provider.
    async function captureThemes() {
      const theme = name => page.evaluate(name => {
        document.documentElement.dataset.fiPanelTheme = name;
        if (!document.querySelector('link[href*="/assets/themes.css"]')) {
          const link = document.createElement('link');
          link.rel = 'stylesheet'; link.href = '/admin/assets/themes.css';
          document.querySelector('link[href*="/assets/panel.bundle.css"]').after(link);
          return new Promise(resolve => { link.onload = resolve; });
        }
      }, name);
      await go('/admin/products');
      if (await page.getByRole('button', { name: 'Seed demo products' }).count())
        await live(() => page.getByRole('button', { name: 'Seed demo products' }).click());
      for (const [name, url] of [['list', '/admin/products'], ['tabs', '/admin/schema-demos/create']]) {
        for (const preset of ['noir', 'sharp', 'soft']) {
          await go(url);
          if (name === 'tabs') await page.locator('.fi-sc-tabs').first().scrollIntoViewIfNeeded();
          await theme(preset);
          await shot(`theme-${preset}-${name}`, { full: false });
        }
      }
    }

    if (process.argv.includes('--topics-only')) {
      await captureInfolist(false);
      await go('/admin/products');
      await live(() => page.getByRole('button', { name: 'Seed demo products' }).click());
      await captureColumns();
      assert.deepEqual(errors, []);
      console.log(`Saved ${taken.length * 2} topic screenshots`);
      return;
    }

    // ---- Posts: dashboard, list, forms, view, modals
    for (const [title, body] of [['Welcome to DotBlaze.Panel', 'A resource, not another controller. Define the form and the table once.'],
      ['Shipping the release notes', 'Everything that changed in this release.'], ['Your next product starts here', 'Created through the panel.']]) {
      await go('/admin/posts/create');
      await page.getByLabel('Title').fill(title); await page.getByLabel('Body').fill(body);
      await page.getByRole('button', { name: 'Create record' }).click(); await page.waitForURL('**/admin/posts');
    }
    await go('/admin');
    await page.waitForFunction(() => window.Chart && document.querySelector('.fi-wi-chart canvas') && Chart.getChart(document.querySelector('.fi-wi-chart canvas')));
    await shot('dashboard');
    await go('/admin/posts');
    await shot('list');
    await go('/admin/posts/create');
    await shot('create');
    const id = (await page.evaluate(async () => (await (await fetch('/admin/posts')).text()).match(/\/admin\/posts\/(\d+)\/edit/)[1]));
    await go(`/admin/posts/${id}/edit`);
    await shot('edit');
    await go(`/admin/posts/${id}`);
    await shot('view');
    await go('/admin/posts');
    await page.getByRole('row').filter({ hasText: 'Welcome to DotBlaze.Panel' }).getByRole('button', { name: 'Actions', exact: true }).click();
    await shot('action-group', { full: false });
    await page.keyboard.press('Escape'); await page.mouse.click(10, 10);
    await page.getByRole('row').filter({ hasText: 'Welcome to DotBlaze.Panel' }).getByRole('link', { name: 'Delete', exact: true }).click();
    await page.getByRole('dialog').waitFor();
    await shot('delete-modal', { full: false });
    await go('/admin/posts');
    await page.getByRole('row').filter({ hasText: 'Shipping the release notes' }).getByRole('button', { name: 'Actions', exact: true }).click();
    await live(() => page.getByRole('menuitem', { name: 'Change title' }).click());
    await dialog().waitFor();
    await shot('slide-over', { full: false });

    // ---- Shell: user menu, sidebar, dark mode, notifications, custom page
    await go('/admin');
    await page.getByLabel('User menu').click();
    await shot('user-menu', { full: false });
    await page.keyboard.press('Escape'); await page.mouse.click(700, 500);
    await nav().getByRole('button', { name: 'Help' }).click();
    await shot('navigation-groups', { full: false });
    await page.getByRole('button', { name: 'Collapse sidebar' }).click();
    await shot('sidebar-collapsed', { full: false });
    await page.getByRole('button', { name: 'Collapse sidebar' }).click();
    await go('/admin/reports');
    await page.waitForFunction(() => window.Chart && document.querySelector('.fi-wi-chart canvas') && Chart.getChart(document.querySelector('.fi-wi-chart canvas')));
    await shot('custom-page');
    await page.getByRole('button', { name: 'Send report notification' }).click();
    await page.getByRole('button', { name: 'Notifications (1 unread)' }).waitFor();
    await shot('toast', { full: false });
    await page.waitForTimeout(500);
    await page.getByRole('button', { name: 'Notifications (1 unread)' }).click();
    await page.getByRole('dialog', { name: /Notifications/ }).waitFor();
    await shot('database-notifications', { full: false });

    // ---- Forms
    await go('/admin/form-showcase/create');
    await shot('forms-create');
    await go('/admin/form-showcase/create');
    await page.evaluate(() => document.querySelectorAll('form').forEach(form => form.noValidate = true));
    const save = page.getByRole('button', { name: 'Create record' }).first();
    await save.click(); await settle();
    await page.locator('.fi-fo-field-error, [data-error], .fi-error').first().scrollIntoViewIfNeeded().catch(() => {});
    await shot('forms-validation', { full: false });

    // ---- Schemas / infolists
    await go('/admin/schema-demos/create');
    await shot('schemas-tabs');
    await page.getByRole('tablist', { name: 'Options' }).getByRole('tab', { name: /Details/ }).click();
    await shot('schemas-tab-details');
    await go('/admin/schema-wizards/create');
    await shot('schemas-wizard');
    await page.getByLabel('Name').fill('Showcase record');
    await page.getByLabel('Email').fill('showcase@example.test');
    await captureInfolist(true);

    // ---- Tables
    await go('/admin/products');
    await shot('tables-empty');
    await live(() => page.getByRole('button', { name: 'Seed demo products' }).click());
    await shot('tables');
    await captureColumns();
    await page.locator('summary[aria-label="Filter"]').click();
    await shot('tables-filters', { full: false });
    await page.locator('summary[aria-label="Filter"]').click();
    const columns = page.locator('summary[aria-label*="olumn" i]').first();
    if (await columns.count()) { await columns.click(); await shot('tables-columns', { full: false }); await columns.click(); }
    await go('/admin/product-gallery');
    await shot('tables-gallery');
    await go('/admin/supplier-catalog');
    await shot('tables-custom-query');

    // ---- Actions
    await go('/admin/showcase-tasks');
    await live(() => page.getByRole('button', { name: 'New task' }).click());
    await dialog().getByLabel('Title').fill('Write the docs');
    await shot('actions-create-modal', { full: false });
    await live(() => dialog().getByRole('button', { name: 'Create & create another' }).click());
    await dialog().getByLabel('Title').fill('Ship the release');
    await live(() => dialog().getByRole('button', { name: 'Create', exact: true }).click());
    await dialog().waitFor({ state: 'detached' });
    await page.getByRole('cell', { name: 'Ship the release', exact: true }).waitFor();
    await shot('actions-table');
    const row = page.getByRole('row').filter({ hasText: 'Write the docs' });
    await row.getByRole('button', { name: 'Actions', exact: true }).click();
    await shot('actions-row-menu', { full: false });
    await page.keyboard.press('Escape'); await page.mouse.click(10, 10);
    await live(() => row.getByRole('button', { name: 'View', exact: true }).click());
    await shot('actions-view-modal', { full: false });
    await live(() => dialog().getByRole('button', { name: 'Close', exact: true }).last().click());
    await page.locator('tbody tr input[type=checkbox]').first().check().catch(() => {});
    await settle();
    await shot('actions-bulk', { full: false });

    // ---- Built-in themes
    await captureThemes();

    // ---- Mobile
    await page.setViewportSize({ width: 390, height: 844 });
    await go('/admin/posts');
    await shot('mobile-list', { full: false });
    await page.getByRole('button', { name: /open sidebar|menu/i }).first().click().catch(() => {});
    await page.waitForTimeout(300);
    await shot('mobile-drawer', { full: false });

    assert.deepEqual(errors, [], `browser errors: ${errors.join('; ')}`);
    console.log(`Saved ${taken.length * 2} panel screenshots (${taken.join(', ')}) to docs/images/panel`);
  } finally {
    if (browser) await browser.close();
    if (server) { server.kill(); await new Promise(resolve => server.once('exit', resolve)).catch(() => {}); }
    if (temp) console.log(`Isolated run files: ${temp}`);
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
