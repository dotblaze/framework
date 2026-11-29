// Generate docs images from the actual Blade components, not hand-written HTML replicas.
// npm run screenshots:ui starts an isolated SampleApp; BASE_URL reuses an existing one.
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
const output = path.join(root, 'docs/images/ui');
const components = ['avatar', 'button', 'field', 'input', 'textarea', 'select', 'checkbox'];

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
  let server, browser, temp, log;
  try {
    let base = process.env.BASE_URL;
    if (!base) {
      temp = fs.mkdtempSync(path.join(os.tmpdir(), 'dotblaze-ui-screenshots-'));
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
      log = fs.openSync(path.join(temp, 'server.log'), 'w');
      server = spawn('dotnet', [dll], { cwd: app, env, stdio: ['ignore', log, log] });
      let ready = false;
      for (let i = 0; i < 100; i++) {
        if (server.exitCode !== null) throw new Error(`SampleApp exited; see ${temp}/server.log`);
        try { if ((await fetch(`${base}/ui`, { signal: AbortSignal.timeout(1000) })).ok) { ready = true; break; } } catch {}
        await new Promise(resolve => setTimeout(resolve, 200));
      }
      if (!ready) throw new Error(`SampleApp did not become ready; see ${temp}/server.log`);
    }
    browser = await chromium.launch();
    const page = await browser.newPage({ viewport: { width: 1000, height: 800 }, deviceScaleFactor: 2,
      colorScheme: 'light', reducedMotion: 'reduce', locale: 'en-US' });
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    const response = await page.goto(new URL('/ui', base).href);
    assert.equal(response.status(), 200);
    await page.evaluate(() => document.fonts.ready);
    assert.equal(await page.locator('[data-ui-preview]').count(), components.length);
    assert.equal(await page.locator('[data-ui-preview=button] .ui-button-primary').first().evaluate(el => getComputedStyle(el).backgroundColor), 'rgb(67, 56, 202)', 'Build the sample UI CSS before taking screenshots');
    for (const name of components) {
      const card = page.locator(`[data-ui-preview="${name}"]`);
      await card.scrollIntoViewIfNeeded();
      await page.mouse.move(0, 0);
      await card.evaluate(async el => {
        await Promise.all([...el.querySelectorAll('img')].map(img => img.decode()));
        if ([...el.querySelectorAll('*')].some(node => node.tagName.toLowerCase().startsWith('x-')))
          throw new Error('An unrendered component tag was found');
      });
      fs.mkdirSync(output, { recursive: true });
      await card.screenshot({ path: path.join(output, `${name}.png`), animations: 'disabled', caret: 'hide' });
      console.log(`Saved docs/images/ui/${name}.png`);
    }
    assert.deepEqual(errors, []);
  } finally {
    await browser?.close();
    if (server && server.exitCode === null) {
      const stopped = once(server, 'exit');
      server.kill();
      await stopped;
    }
    if (log !== undefined) fs.closeSync(log);
    // Keep the isolated log/database to diagnose failures; never touch the developer's database.
    if (temp) console.log(`Isolated run files: ${temp}`);
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
