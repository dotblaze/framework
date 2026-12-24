// Passkeys in Chromium with a virtual authenticator. WebAuthn needs a host name, so the server must also accept http://localhost.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const register = require('./register');
const port = new URL(process.env.BASE_URL ?? 'http://127.0.0.1:5077').port;
const base = 'http://localhost:' + port;

(async () => {
    const browser = await chromium.launch();
    try {
        const { email } = await register(browser, 'passkey');
        const context = await browser.newContext();
        const page = await context.newPage();
        const errors = [];
        page.on('pageerror', e => errors.push(e.message));
        const cdp = await context.newCDPSession(page);
        await cdp.send('WebAuthn.enable');
        const { authenticatorId } = await cdp.send('WebAuthn.addVirtualAuthenticator', { options: {
            protocol: 'ctap2', transport: 'internal', hasResidentKey: true, hasUserVerification: true, isUserVerified: true, automaticPresenceSimulation: true,
        } });

        // Leave the page first: a response still on its way would set the session cookie again.
        const logOut = async () => { await page.goto('about:blank'); await context.clearCookies(); };

        await page.goto(base + '/login');
        await page.locator('[name=Email]').fill(email);
        await page.locator('[name=Password]').fill('preview-password-123');
        await page.getByRole('button', { name: 'Log in', exact: true }).click();
        await page.waitForURL(base + '/posts');
        await page.goto(base + '/settings');
        await page.locator('input[type=password]').fill('preview-password-123');
        await page.locator('input[type=password]').press('Enter');
        await page.waitForURL(base + '/settings');

        await page.locator('#add-passkey [name=name]').fill('Virtual key');
        await page.getByRole('button', { name: 'Add a passkey' }).click();
        await page.locator('[data-passkeys] li', { hasText: 'Virtual key' }).waitFor();
        assert.equal((await cdp.send('WebAuthn.getCredentials', { authenticatorId })).credentials.length, 1);

        // The device already has one: the browser refuses.
        await page.locator('#add-passkey [name=name]').fill('Again');
        await page.getByRole('button', { name: 'Add a passkey' }).click();
        await page.locator('#passkey-error:not(:empty)').waitFor();

        await logOut();
        await page.goto(base + '/login/passkey');
        await page.getByRole('button', { name: 'Use a passkey' }).click();
        await page.waitForURL(url => url.pathname !== '/login/passkey');
        await page.goto(base + '/posts');
        assert.equal(new URL(page.url()).pathname, '/posts');

        // A passkey confirms the password.
        await page.goto(base + '/settings');
        assert.equal(new URL(page.url()).pathname, '/confirm-password');
        await page.addScriptTag({ url: '/_dotblaze/passkeys.js' });
        await page.evaluate(() => Passkeys.confirm());
        await page.goto(base + '/settings');
        await page.locator('[data-passkeys] li').getByRole('button', { name: 'Delete' }).click();
        await page.locator('[data-passkeys] li').waitFor({ state: 'detached' });

        await logOut();
        await page.goto(base + '/login/passkey');
        await page.getByRole('button', { name: 'Use a passkey' }).click();
        await page.locator('[role=alert]', { hasText: 'could not be verified' }).waitFor();
        assert.deepEqual(errors, []);
        console.log('Passkeys passed: register, log in, confirm, delete.');
    } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
