const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const register = require('./register');
const { BASE_URL: base, SPA_CLIENT: client } = process.env;
assert.equal(process.env.APP_ENV, 'Testing');
assert.equal(new URL(base).hostname, '127.0.0.1');

(async () => {
    const browser = await chromium.launch();
    try {
        const { context, email } = await register(browser, 'Writer');
        const page = await context.newPage();
        page.setDefaultTimeout(5000);
        const errors = [];
        page.on('pageerror', error => errors.push(error.message));
        await page.goto(base);
        const url = base + '/_visit/' + client;
        assert.equal(page.url(), url);
        await page.getByText(email).click();
        await page.getByRole('heading', { name: 'Profile' }).waitFor();
        await page.getByText('Back to posts').click();
        await page.getByText('Sign out').click();
        await page.goto(base + '/login');
        await page.locator('[name="Email" i]').fill(email);
        await page.locator('[name="Password" i]').fill('preview-password-123');
        await page.locator('[name="Password" i]').press('Enter');
        await page.waitForURL(url);
        const inertia = client.startsWith('inertia-');
        const version = inertia
            ? await page.locator('#app').evaluate(el => JSON.parse(el.dataset.page).version)
            : await page.locator('#page').evaluate(el => JSON.parse(el.textContent).version);
        assert.ok(version.includes('?v='));
        const stale = await context.request.get(url, { headers: inertia ? { 'X-Inertia': 'true', 'X-Inertia-Version': 'old' } : { 'X-DotBlaze-Visit': '1', 'X-DotBlaze-Version': 'old' } });
        assert.equal(stale.status(), 409);
        if (inertia) assert.equal(stale.headers()['x-inertia-location'], new URL(url).pathname);
        const click = name => page.getByRole('button', { name, exact: true }).click();
        await click('Create');
        await page.getByText('Enter a title and body.').waitFor();
        await page.getByLabel('title').fill('Example');
        await page.getByLabel('body').fill('Example content');
        await click('Create');
        await page.getByText('Post saved.').waitFor();
        await click('Edit');
        await page.waitForURL(/edit=/);
        await page.reload();
        await page.getByText('Update').waitFor();
        assert.equal(await page.getByRole('status').innerText(), '');
        await page.goBack();
        await page.getByText('Create').waitFor();
        await page.goForward();
        await page.getByText('Update').waitFor();
        await page.getByLabel('title').fill('Revised');
        await click('Update');
        await page.getByText('Revised').waitFor();
        await click('Delete');
        await page.getByText('Post deleted.').waitFor();
        assert.equal(await page.locator('li').count(), 0);
        await context.clearCookies();
        await click('Create');
        await page.waitForURL(/login/);
        assert.deepEqual(errors, []);
        console.log(client + ' starter passed');
    } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
