// Regression: a topbar slide-over must cover the sidebar's separate stacking context.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const path = require('node:path');

(async () => {
  const browser = await chromium.launch();
  try {
    for (const width of [1280, 390]) {
      for (const dark of [false, true]) {
        const page = await browser.newPage({ viewport: { width, height: 850 } });
        await page.setContent(`
          <html data-theme-default="${dark ? 'dark' : 'light'}">
          <body class="fi-body fi-body-has-sidebar fi-body-has-navigation">
            <div class="fi-layout">
              <aside class="fi-sidebar"><a href="#sidebar">Sidebar link</a></aside>
              <div class="fi-main-ctn">
                <div class="fi-topbar-ctn"><header class="fi-topbar">
                  <button data-fi-open="notifications">Notifications</button>
                  <div id="notifications" class="fi-modal fi-modal-slide-over" data-fi-slide-over hidden>
                    <div class="fi-modal-close-overlay" data-fi-close></div>
                    <div class="fi-modal-window" role="dialog">
                      <button class="fi-icon-btn" data-fi-close>Close</button>
                    </div>
                  </div>
                </header></div>
              </div>
            </div>
          </body></html>`);
        await page.addStyleTag({ path: path.resolve(__dirname, '../../src/DotBlaze.Panel/assets/panel.bundle.css') });
        await page.addScriptTag({ path: path.resolve(__dirname, '../../src/DotBlaze.Panel/assets/js/00-panel.js') });
        const opener = page.getByRole('button', { name: 'Notifications' });
        await opener.click();
        // Cover the left edge, where the desktop sidebar or an open mobile drawer sits.
        if (width < 1024) await page.evaluate(() => document.body.classList.add('fi-sidebar-open'));
        await page.waitForFunction(mobile => mobile
          ? !!document.elementFromPoint(20, 200)?.closest('.fi-modal-window')
          : document.elementFromPoint(20, 200)?.matches('.fi-modal-close-overlay'), width < 1024);
        assert.equal(await page.locator('[role="dialog"]').isVisible(), true);
        if (width >= 1024) await page.mouse.click(20, 200);
        else await page.getByRole('button', { name: 'Close', exact: true }).click();
        assert.equal(await page.locator('#notifications').isHidden(), true);
        if (width >= 1024) {
          assert.equal(await page.evaluate(() => !!document.elementFromPoint(20, 200)?.closest('.fi-sidebar')), true);
          assert.equal(await opener.evaluate(el => el === document.activeElement), true);
        }
        await page.close();
      }
    }
    console.log('Notification backdrop covers the sidebar on desktop/mobile in light/dark themes and closes on click.');
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
