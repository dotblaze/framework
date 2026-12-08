const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const path = require('node:path');

(async () => {
  const browser = await chromium.launch();
  try {
    const page = await browser.newPage({ viewport: { width: 375, height: 800 } });
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.setContent('<form><label for="code">Verification code</label><input id="code" class="ui-control ui-otp" name="code" type="text" minlength="6" maxlength="6" pattern="[0-9]{6}" autocomplete="one-time-code" required><button type="reset">Reset</button></form>');
    await page.addStyleTag({ path: path.resolve(__dirname, '../../src/DotBlaze.UI/assets/ui.css') });
    await page.addScriptTag({ path: path.resolve(__dirname, '../../src/DotBlaze.UI/assets/ui.bundle.js') });
    const input = page.getByLabel('Verification code');
    const digits = () => page.locator('.ui-otp-slots > span').allTextContents();
    assert.equal(await page.locator('.ui-otp-slots > span').count(), 6);
    await input.focus();
    await page.keyboard.insertText('012345'); // Paste/autofill arrives as one native input update.
    assert.deepEqual(await digits(), ['0', '1', '2', '3', '4', '5']);
    assert.equal(await input.evaluate(el => el.checkValidity()), true);
    assert.equal(await input.evaluate(el => new FormData(el.form).get('code')), '012345');
    await page.keyboard.press('ArrowLeft');
    await page.keyboard.press('Backspace');
    assert.equal(await input.inputValue(), '01235');
    await input.fill('abc');
    assert.equal(await input.evaluate(el => el.checkValidity()), false);
    await page.getByRole('button', { name: 'Reset' }).click();
    await page.waitForFunction(() => document.querySelector('.ui-otp-slots').textContent === '');
    assert.deepEqual(await digits(), ['', '', '', '', '', '']);
    await page.evaluate(() => { DotBlazeUI.init(); DotBlazeUI.init(); });
    assert.equal(await page.locator('.ui-otp-group').count(), 1);
    await input.fill('654321');
    await page.evaluate(() => document.documentElement.classList.add('dark'));
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true);
    assert.equal(await page.locator('.ui-otp-slots').getAttribute('aria-hidden'), 'true');
    assert.deepEqual(errors, []);
    console.log('OTP passed: six slots, native editing/paste, leading zero, form value, validation, reset, repeated initialization and mobile width.');
  } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
