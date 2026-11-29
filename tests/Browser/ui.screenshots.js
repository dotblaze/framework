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
const components = ["avatar", "button", "field", "input", "textarea", "select", "checkbox", "combobox", "accordion", "badge", "breadcrumbs", "callout", "card", "heading", "progress", "radio", "separator", "skeleton", "slider", "switch", "text", "toggle"];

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
    // omitBackground removes the browser canvas, not painted ancestor backgrounds.
    await page.addStyleTag({ content: 'html, body, body *:has([data-ui-preview]) { background: transparent !important; }' });
    assert.equal(await page.locator('[data-ui-preview]').count(), components.length);
    fs.mkdirSync(output, { recursive: true });
    for (const mode of ['light', 'dark']) {
      await page.emulateMedia({ colorScheme: mode });
      await page.evaluate(mode => document.documentElement.classList.toggle('dark', mode === 'dark'), mode);
      assert.equal(await page.locator('[data-ui-preview=button] .ui-button-primary').first().evaluate(el => getComputedStyle(el).backgroundColor),
        mode === 'dark' ? 'rgb(255, 255, 255)' : 'rgb(39, 39, 42)', 'Build the sample UI CSS before taking screenshots');
      for (const name of components) {
        const card = page.locator(`[data-ui-preview="${name}"]`);
        await card.scrollIntoViewIfNeeded();
        await page.mouse.move(0, 0);
        assert.equal(await card.evaluate(el => getComputedStyle(el).backgroundColor), mode === 'dark' ? 'rgb(24, 24, 27)' : 'rgb(255, 255, 255)');
        await card.evaluate(async el => {
          await Promise.all([...el.querySelectorAll('img')].map(img => img.decode()));
          if ([...el.querySelectorAll('*')].some(node => node.tagName.toLowerCase().startsWith('x-')))
            throw new Error('An unrendered component tag was found');
        });
        // Show the combobox searching: open the multiple select with a query, with room for its list in the card.
        if (name === 'combobox') {
          await page.locator('#catalog-languages-search').focus();
          await page.keyboard.type('an');
          await page.locator('#catalog-languages-listbox:not([hidden])').waitFor();
          await card.evaluate(el => {
            const overflow = el.querySelector('[role=listbox]:not([hidden])').getBoundingClientRect().bottom - el.getBoundingClientRect().bottom;
            el.style.paddingBottom = `${parseFloat(getComputedStyle(el).paddingBottom) + overflow + 32}px`;
          });
        }
        // Keep existing light image URLs as the Markdown fallback.
        const filename = `${name}${mode === 'dark' ? '-dark' : ''}.png`;
        const png = await card.screenshot({ path: path.join(output, filename), omitBackground: true, animations: 'disabled', caret: 'hide' });
        const alpha = await page.evaluate(async base64 => {
          const image = new Image();
          image.src = `data:image/png;base64,${base64}`;
          await image.decode();
          const canvas = document.createElement('canvas');
          canvas.width = image.naturalWidth;
          canvas.height = image.naturalHeight;
          const context = canvas.getContext('2d');
          context.drawImage(image, 0, 0);
          return [[0, 0], [canvas.width - 1, 0], [0, canvas.height - 1], [canvas.width - 1, canvas.height - 1], [canvas.width / 2, 40]]
            .map(([x, y]) => context.getImageData(x, y, 1, 1).data[3]);
        }, png.toString('base64'));
        assert.deepEqual(alpha, [0, 0, 0, 0, 255], `${filename}: corners must be transparent and card opaque`);
        if (name === 'combobox') {
          await page.keyboard.press('Escape');
          await page.evaluate(() => document.activeElement.blur());
          await card.evaluate(el => { el.style.paddingBottom = ''; });
        }
        console.log(`Saved docs/images/ui/${filename}`);
      }
    }
    // Exercise the actual documentation markup, including switching themes without reloading.
    const docs = fs.readFileSync(path.join(root, 'docs/ui.md'), 'utf8');
    const pictures = docs.match(/<picture>[\s\S]*?<\/picture>/g) ?? [];
    assert.equal(pictures.length, components.length);
    await page.route('https://ui-docs.test/**', route => {
      const filename = path.basename(new URL(route.request().url()).pathname);
      const allowed = components.flatMap(name => [`${name}.png`, `${name}-dark.png`]);
      return allowed.includes(filename)
        ? route.fulfill({ contentType: 'image/png', body: fs.readFileSync(path.join(output, filename)) })
        : route.abort();
    });
    await page.setContent('<base href="https://ui-docs.test/">' + pictures.join('\n'));
    for (const mode of ['dark', 'light', 'dark']) {
      await page.emulateMedia({ colorScheme: mode });
      await page.waitForFunction(({ names, mode }) => names.every(name => {
        const image = [...document.images].find(img => img.getAttribute('src') === `images/ui/${name}.png`);
        return image?.complete && image.naturalWidth > 0 && image.currentSrc.endsWith(`/ui/${name}${mode === 'dark' ? '-dark' : ''}.png`);
      }), { names: components, mode });
    }
    console.log('Verified all documentation pictures switch between dark and light without a reload');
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
