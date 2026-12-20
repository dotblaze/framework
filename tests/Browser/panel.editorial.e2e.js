// Run with a Testing SampleApp and the same isolated SQLite database as the server.
const { chromium } = require('playwright');
const { execFileSync } = require('node:child_process');
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const base = process.env.BASE_URL ?? 'http://127.0.0.1:5077';
assert.ok(process.env.APP_ENV === 'Testing' && path.isAbsolute(process.env.database__connections__sqlite__database));

async function register(browser, name) {
    const context = await browser.newContext({ viewport: { width: 390, height: 850 } });
    const email = name + Date.now() + '@example.test';
    const html = await (await context.request.get(base + '/register')).text();
    const token = html.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
    const response = await context.request.post(base + '/register', { form: {
        Name: name, Email: email, Password: 'preview-password-123', PasswordConfirmation: 'preview-password-123',
        __RequestVerificationToken: token
    } });
    assert.equal(response.status(), 200);
    let link;
    for (let retry = 0; retry < 20 && !link; retry++) {
        const bytes = fs.readFileSync(process.env.SERVER_LOG);
        const log = bytes.toString(bytes[0] === 0xff ? 'utf16le' : 'utf8');
        const recipient = log.lastIndexOf('To: ' + email);
        if (recipient >= 0)
            link = log.slice(recipient).match(/Verify Email Address: https?:\/\/[^/\s]+(\/verify-email\/(\d+)\/\S+)\s/);
        if (!link) await new Promise(done => setTimeout(done, 100));
    }
    assert.ok(link);
    assert.equal((await context.request.get(base + link[1].replace(/=3D/g, '=').replace(/&amp;/g, '&'))).status(), 200);
    return { id: link[2], email, context };
}

(async () => {
    const browser = await chromium.launch();
    try {
        const admin = await register(browser, 'Manager');
        const editor = await register(browser, 'Editor');
        const reviewer = await register(browser, 'Reviewer');
        const result = execFileSync('dotnet', ['bin/Debug/net10.0/SampleApp.dll', 'editorial:setup',
            'News', admin.id, editor.id, reviewer.id], {
            cwd: path.resolve(__dirname, '../../samples/SampleApp'), encoding: 'utf8'
        });
        const team = base + result.match(/\/editorial\/\d+/)[0];
        if (process.env.TEST_OPERATIONS) {
            await require('./operations.e2e')(base, team, editor, reviewer, admin);
            return;
        }
        const page = await admin.context.newPage();
        page.setDefaultTimeout(7000);
        await page.goto(team + '/roles');
        const manager = page.locator('[data-role-manager]');
        const click = async name => {
            const [response] = await Promise.all([
                page.waitForResponse(r => r.url().includes('/_live/update')),
                manager.getByRole('button', { name, exact: typeof name === 'string' }).click()
            ]);
            assert.equal(response.status(), 200);
            await response.finished();
            await page.evaluate(() => Promise.all(window.Live.all().map(c => c.chain)));
        };
        await click(editor.email);
        await click(/○ editor/);
        await click('Review changes');
        await click('Confirm changes');
        await manager.getByText('Changes saved.').waitFor();
        const hits = await (await editor.context.request.get(team + '/_search?term=Shared')).json();
        const edit = base + hits[0].url + '/edit';
        const form = await editor.context.newPage();
        form.setDefaultTimeout(7000);
        await form.goto(edit);
        await form.getByLabel('Title').fill('Reviewed headline');
        await form.getByRole('button', { name: 'Save changes' }).click();
        await form.waitForURL(team + '/posts');
        const audit = await reviewer.context.newPage();
        audit.setDefaultTimeout(7000);
        await audit.goto(base + hits[0].url + '?event=updated');
        const timeline = audit.getByRole('region', { name: 'Activity history' });
        assert.equal(await timeline.locator('del').innerText(), 'Shared headline');
        assert.equal(await timeline.locator('ins').innerText(), 'Reviewed headline');
        await click(editor.email);
        await click(/✓ editor/);
        await click('Review changes');
        await click('Confirm changes');
        assert.equal((await editor.context.request.get(edit)).status(), 403);
        console.log('Editorial browser: assignment, scoped search, edit, timeline and revocation passed.');

        await page.goto(base + '/admin/teams');
        await page.getByLabel('Team name').fill('Test workspace');
        await page.getByRole('button', { name: 'Create team', exact: true }).click();
        await page.getByText('Team created.').waitFor();
        await page.getByLabel('Member email').fill(editor.email);
        await page.getByRole('button', { name: 'Invite', exact: true }).click();
        await page.getByText('Invitation sent.').waitFor();
        await form.goto(base + '/admin/teams');
        await form.getByRole('button', { name: 'Accept invitation' }).click();
        await form.getByText('Invitation accepted.').waitFor();
        await form.goto(base + '/teams');
        await form.getByRole('link', { name: 'Test workspace', exact: true }).click();
        const notes = form.url() + '/notes';
        await form.goto(notes);
        const views = form.locator('[data-saved-views]');
        await views.locator('summary').click();
        await views.getByLabel('View name').fill('My notes');
        await views.getByRole('button', { name: 'Save view' }).click();
        await form.getByText('Views updated.').waitFor();
        await form.reload();
        await views.locator('summary').click();
        await views.getByRole('button', { name: 'My notes' }).waitFor();
        await page.goto(notes);
        assert.equal(await page.locator('[data-saved-views]').getByText('My notes').count(), 0);
        console.log('Workspace browser: invitation, acceptance, team picker and private saved views passed.');
    } finally {
        await browser.close();
    }
})().catch(error => { console.error(error); process.exitCode = 1; });
