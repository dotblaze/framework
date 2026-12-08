// Capture real Live examples in an isolated SampleApp; BASE_URL + SERVER_LOG reuse a test instance.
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
const output = path.join(root, 'docs/images/live');
function run(command, args, env) {
  const result = spawnSync(command, args, { cwd: app, env, stdio: 'inherit' });
  if (result.error) throw result.error;
  assert.equal(result.status, 0, `${command} failed`);
}
(async () => {
  let browser, server, temp, log;
  try {
    let base = process.env.BASE_URL, serverLog = process.env.SERVER_LOG;
    if (!base) {
      temp = fs.mkdtempSync(path.join(os.tmpdir(), 'dotblaze-live-screenshots-'));
      const listener = net.createServer().listen(0, '127.0.0.1');
      await once(listener, 'listening');
      base = `http://127.0.0.1:${listener.address().port}`;
      await new Promise(resolve => listener.close(resolve));
      const env = { ...process.env, APP_ENV: 'Testing', ASPNETCORE_ENVIRONMENT: 'Testing', ASPNETCORE_URLS: base,
        APP_URL: base, app__url: base, database__default: 'sqlite', database__connections__sqlite__database: path.join(temp, 'app.db'),
        session__driver: 'memory', queue__default: 'sync', mail__default: 'log', app__keys_path: path.join(temp, 'keys'),
        filesystems__disks__local__root: path.join(temp, 'private'), filesystems__disks__public__root: path.join(temp, 'public') };
      run(process.platform === 'win32' ? 'cmd.exe' : 'npm', process.platform === 'win32' ? ['/c', 'npm run build'] : ['run', 'build'], env);
      run('dotnet', ['build', '--verbosity', 'quiet'], env);
      const dll = path.join(app, 'bin/Debug/net10.0/SampleApp.dll');
      run('dotnet', [dll, 'migrate'], env);
      serverLog = path.join(temp, 'server.log');
      log = fs.openSync(serverLog, 'w');
      server = spawn('dotnet', [dll], { cwd: app, env, stdio: ['ignore', log, log] });
      let ready = false;
      for (let i = 0; i < 100; i++) {
        if (server.exitCode !== null) throw new Error(`SampleApp exited: ${serverLog}`);
        try { if ((await fetch(base, { signal: AbortSignal.timeout(1000) })).ok) { ready = true; break; } } catch {}
        await new Promise(resolve => setTimeout(resolve, 200));
      }
      assert(ready, `SampleApp not ready: ${serverLog}`);
    }
    assert(serverLog, 'SERVER_LOG is required to read the verification email');
    browser = await chromium.launch();
    const context = await browser.newContext({ viewport: { width: 1100, height: 900 }, deviceScaleFactor: 2, reducedMotion: 'reduce' });
    const page = await context.newPage(), errors = [], taken = [];
    page.on('pageerror', error => errors.push(error.message));
    fs.mkdirSync(output, { recursive: true });
    async function shot(name, locator) {
      await page.evaluate(() => document.fonts.ready);
      for (const mode of ['light', 'dark']) {
        await page.emulateMedia({ colorScheme: mode });
        await page.evaluate(mode => document.documentElement.classList.toggle('dark', mode === 'dark'), mode);
        await page.mouse.move(0, 0);
        await locator.screenshot({ path: path.join(output, `${name}${mode === 'dark' ? '-dark' : ''}.png`), animations: 'disabled' });
      }
      taken.push(name);
    }
    await page.goto(base);
    await page.locator('[data-count]').first().waitFor();
    await page.getByRole('button', { name: '+', exact: true }).first().click();
    await page.waitForFunction(() => document.querySelector('[data-count]').textContent.trim() === '1');
    await shot('counter', page.locator('[data-count]').first().locator('..'));
    await page.getByRole('button', { name: 'Add counter' }).click();
    await page.waitForFunction(() => document.querySelectorAll('[data-count]').length === 2);
    await page.getByLabel('Counter group title').fill('Independent counters');
    await page.getByRole('heading', { name: 'Independent counters' }).waitFor();
    assert.equal((await page.locator('[data-count]').first().textContent()).trim(), '1');
    await shot('nesting', page.locator('[data-live-example]'));
    await page.goto(base + '/register');
    await page.locator('[name="Name"]').fill('Live demo');
    await page.locator('[name="Email"]').fill(`live-docs-${Date.now()}@example.test`);
    await page.locator('[name="Password"]').fill('preview-password-123');
    await page.locator('[name="PasswordConfirmation"]').fill('preview-password-123');
    await page.locator('main button[type="submit"]').click();
    await page.waitForURL('**/verify-email');
    const bytes = fs.readFileSync(serverLog);
    const text = bytes.toString(bytes[0] === 0xff && bytes[1] === 0xfe ? 'utf16le' : 'utf8');
    const links = [...text.matchAll(/https?:\/\/[^/\s]+(\/verify-email\/[^\s"<]+)/g)];
    assert(links.length, 'Verification email logged');
    await page.goto(base + links.at(-1)[1].replaceAll('=3D', '=').replaceAll('&amp;', '&'));
    await page.goto(base + '/posts/create');
    await shot('form', page.locator('[data-live-example]'));
    await page.locator('#post-title').focus();
    await page.locator('#post-body').focus();
    await page.locator('#post-title-error').waitFor();
    await shot('validation', page.locator('[data-live-example]'));
    await page.locator('#post-title').fill('Building interactive pages with Live');
    await page.locator('#post-body').fill('A C# component, a Blade view, and a server-validated action. No custom JavaScript required.');
    await page.locator('input[type="file"]').setInputFiles({ name: 'cover.png', mimeType: 'image/png', buffer: fs.readFileSync(path.join(root, 'docs/images/ui/avatar.png')) });
    await page.locator('[data-cover]').waitFor();
    await shot('upload', page.locator('[data-live-example]'));
    await page.getByRole('button', { name: 'Save', exact: true }).click();
    await page.waitForURL(/\/posts\/\d+$/);
    await page.goto(base + '/posts');
    await page.locator('input[type="search"]').fill('interactive');
    await page.waitForFunction(() => new URL(location.href).searchParams.get('search') === 'interactive');
    await page.getByRole('link', { name: 'Building interactive pages with Live' }).waitFor();
    await shot('search', page.locator('[data-live-example]'));
    await page.locator('input[type="search"]').fill('no-matching-record');
    await page.getByText('No posts match your search.').waitFor();
    await shot('empty-search', page.locator('[data-live-example]'));
    assert.deepEqual(errors, []);
    console.log(`Saved ${taken.length * 2} Live screenshots: ${taken.join(', ')}`);
  } finally {
    if (browser) await browser.close();
    if (server && server.exitCode === null) { server.kill(); await once(server, 'exit'); }
    if (log !== undefined) fs.closeSync(log);
    if (temp) console.log(`Isolated run files: ${temp}`);
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
