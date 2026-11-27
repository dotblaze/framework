// Browser test of live components (live.js) against the running sample app. See .github/workflows/ci.yml (job "browser").
const { chromium } = require('playwright');
const fs = require('fs');
const os = require('os');
const path = require('path');
// The sample app must be running at BASE_URL with mail:default=log (its log in SERVER_LOG) and queue:default=sync.
const base = process.env.BASE_URL ?? 'http://127.0.0.1:5077';
const serverLog = process.env.SERVER_LOG ?? 'server.log';
const cover = path.join(os.tmpdir(), 'dotblaze-cover.png');
fs.writeFileSync(cover, Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]));
const log = (...a) => console.log('✔', ...a);
const stamp = Date.now();
(async () => {
  const browser = await chromium.launch();
  const context = await browser.newContext();
  const page = await context.newPage();
  page.on('pageerror', e => console.log('PAGE ERROR', e.message));
  page.on('pageerror', e => { if (!e.message.includes('signalR')) process.exitCode = 1; });

  await page.goto(base + '/');
  await page.waitForSelector('text=/posts by \\d+ authors/'); log('lazy stats loaded');
  const first = page.locator('[data-count]').first();
  await page.locator('button:has-text("+")').first().click();
  await page.waitForFunction(() => document.querySelector('[data-count]').textContent === '1'); log('counter increments');
  await page.click('text=Add counter');
  await page.waitForFunction(() => document.querySelectorAll('[data-count]').length === 2);
  if (await first.textContent() !== '1') throw new Error('child lost state'); log('child keeps state when parent re-renders');
  await page.locator('[data-count]').nth(1).locator('xpath=..').locator('button:has-text("+")').click();
  await page.waitForFunction(() => document.querySelectorAll('[data-count]')[1].textContent === '2'); log('second counter step 2');
  await page.waitForFunction(() => window.Alpine);
  await page.evaluate(() => {
    const root = document.querySelector('section[live\\:id]');
    root.insertAdjacentHTML('beforeend', '<div id="bridge" x-data><span id="n" x-text="$live.Counters"></span><button id="b" type="button" x-on:click="$live.Add()">add</button></div>');
  });
  await page.waitForFunction(() => document.getElementById('n')?.textContent === '2');
  await page.click('#b');
  await page.waitForFunction(() => document.querySelectorAll('[data-count]').length === 3);
  log('Alpine $live bridge');
  await page.fill('input[type=text]', 'Live title');
  await page.waitForSelector('h2:has-text("Live title")'); log('live:model.live');

  // register + verify via the logged mail
  await page.evaluate(() => {
    window.navigationMarker = true;
    document.querySelector('a[href="/register"]').setAttribute('live:navigate', '');
  });
  await page.click('a[href="/register"]');
  await page.waitForSelector('[name=PasswordConfirmation]');
  if (!(await page.evaluate(() => window.navigationMarker))) throw new Error('live:navigate reloaded the runtime');
  log('navigated to registration without a reload');
  await page.fill('[name=Name]', 'Eve'); await page.fill('[name=Email]', 'eve' + Date.now() + '@example.com');
  await page.fill('[name=Password]', 'password123'); await page.fill('[name=PasswordConfirmation]', 'password123');
  await page.click('button[type=submit]');
  await page.waitForURL('**/verify-email');
  await new Promise(r => setTimeout(r, 500));
  const link = [...fs.readFileSync(serverLog, 'utf8').matchAll(/https?:\/\/[^\/\s]+(\/verify-email\/[^\s"<]+)/g)].pop()[1];
  await page.goto(base + link.replace(/=3D/g, '=').replace(/&amp;/g, '&'));
  await page.waitForURL('**/posts?verified=1'); log('registered and verified');

  await page.goto(base + '/posts/create');
  await page.focus('[name=Title]'); await page.focus('[name=Body]');
  await page.waitForSelector('text=must not be empty'); log('real-time validation on blur');
  await page.setInputFiles('input[type=file]', cover);
  await page.waitForSelector('[data-cover]:has-text("cover.png")'); log('cover uploaded');
  await page.fill('[name=Title]', 'From the browser ' + stamp);
  await page.fill('[name=Body]', 'Typed in Chromium.');
  await page.click('main button[type=submit]');
  await page.waitForURL(/\/posts\/\d+$/);
  await page.waitForSelector('text=Post created.');
  if (!(await page.locator('img[src^="/storage/covers/"]').count())) throw new Error('no cover'); log('saved with cover, redirected with flash');

  await page.goto(base + '/posts');
  await page.fill('input[type=search]', 'zzz-none');
  await page.waitForSelector('text=No posts match your search.'); log('live search');
  if (new URL(page.url()).searchParams.get('search') !== 'zzz-none') throw new Error('search missing from URL');
  await page.fill('input[type=search]', String(stamp));
  await page.waitForSelector(`a:has-text("From the browser ${stamp}")`); log('search finds post');
  page.once('dialog', d => d.accept());
  await page.click(`article:has-text("From the browser ${stamp}") button:has-text("Delete")`);
  await page.waitForSelector('text=No posts match your search.'); log('delete with live:confirm');

  // A second tab of the same user: the presence channel counts the user once, and a new post is broadcast to its list.
  const tab = await context.newPage();
  await tab.goto(base + '/posts');
  await tab.waitForSelector('text=/^1 online$/'); log('presence channel');
  await page.goto(base + '/posts/create');
  await page.fill('[name=Title]', 'Second ' + stamp); await page.fill('[name=Body]', 'Body');
  await page.click('main button[type=submit]'); await page.waitForURL(/\/posts\/\d+$/);
  await tab.waitForSelector(`a:has-text("Second ${stamp}")`); log('broadcast refreshed another tab');

  await page.goto(base + '/notifications');
  await page.waitForSelector('[data-unread]:not([data-unread="0"])');
  await page.click('text=Mark all as read');
  await page.waitForSelector('[data-unread="0"]'); log('event refreshed the bell');
  await browser.close();
})().catch(e => { console.error('FAILED', e.message); process.exit(1); });

