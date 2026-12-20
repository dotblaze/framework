const assert = require('node:assert/strict');

module.exports = async function exercise(base, team, editor, reviewer, admin) {
    const page = await editor.context.newPage();
    const errors = [];
    page.on('pageerror', e => errors.push(e.message));
    page.setDefaultTimeout(6000);
    await page.goto(base + '/_playground?width=mobile&state=empty');
    await page.getByText('No records').waitFor();
    assert.equal(await page.getByRole('combobox', { name: 'Width', exact: true }).inputValue(), 'mobile');
    await page.getByRole('combobox', { name: 'Theme', exact: true }).selectOption('dark');
    for (const [state, message] of [['loading', 'Loading'], ['error', 'Could not load records'], ['normal', 'Write a post']]) {
        await page.getByRole('combobox', { name: 'State', exact: true }).selectOption(state);
        await page.getByRole('button', { name: 'Preview', exact: true }).press('Enter');
        await page.locator('#preview').getByText(message).first().waitFor();
        assert.equal(await page.locator('#preview').evaluate(el => el.style.maxWidth), '360px');
        assert.equal(await page.locator('#preview').getAttribute('class'), 'dark');
    }
    // Fragment navigation can focus the old target before Live replaces the document body.
    await page.evaluate(() => {
        document.addEventListener('live:navigating', () => { window.previewPending = true; });
        document.addEventListener('live:navigated', () => { window.previewPending = false; });
    });
    for (const name of ['Form', 'Table', 'Widget']) {
        await page.getByRole('link', { name, exact: true }).press('Enter');
        await page.waitForFunction(id => !window.previewPending && document.activeElement.id === id, 'example-' + name.toLowerCase());
    }
    for (const client of ['vue', 'react', 'inertia-vue', 'inertia-react']) {
        await page.goto(base + '/_visit/' + client);
        await page.getByLabel('title').fill(client);
        await page.getByLabel('body').fill('Initial content');
        await page.getByText('Create', { exact: true }).click();
        await page.getByText('Edit', { exact: true }).click();
        await page.waitForURL(/edit=/);
        await page.goBack();
        await page.getByText('Create', { exact: true }).waitFor();
        await page.goForward();
        await page.getByText('Update', { exact: true }).waitFor();
        await page.getByLabel('title').fill(client + ' updated');
        await page.getByText('Update', { exact: true }).click();
        await page.getByText(client + ' updated').waitFor();
        await page.getByText('Delete', { exact: true }).click();
        await page.locator('li').waitFor({ state: 'detached' });
    }
    await page.goto(team + '/operations');
    await page.getByText('Full width', { exact: true }).first().click();
    await page.getByText('Normal width', { exact: true }).first().waitFor();
    await page.getByLabel('Task', { exact: true }).fill('Check invoice');
    await page.getByLabel('Task', { exact: true }).press('Enter');
    await page.getByText('Check invoice', { exact: true }).first().waitFor({ state: 'attached' });
    await page.locator('[data-card]').dragTo(page.locator('[data-lane="Doing"]'));
    await page.locator('[data-lane="Doing"] [data-card]').waitFor();
    await page.getByText('Check conflicts', { exact: true }).click();
    await page.getByText('No date or dependency conflicts.').waitFor();
    const bar = page.locator('[data-bar]');
    await bar.scrollIntoViewIfNeeded();
    const rect = await bar.boundingBox();
    const initialDate = await page.locator('[data-schedule]').evaluate(el => el.previousElementSibling.textContent);
    await page.mouse.move(rect.x + 5, rect.y + 4);
    await page.mouse.down();
    await page.mouse.move(rect.x + 29, rect.y + 4, { steps: 5 });
    await page.mouse.up();
    await page.waitForFunction(before => document.querySelector('[data-schedule]').previousElementSibling.textContent !== before, initialDate);
    await page.getByRole("combobox", { name: "After", exact: true }).selectOption({ label: 'Check invoice' });
    await page.getByRole("combobox", { name: "Parent", exact: true }).selectOption({ label: 'Check invoice' });
    const date = new Date(await page.getByLabel('Start', { exact: true }).inputValue());
    date.setUTCDate(date.getUTCDate() + 2);
    for (const field of ['Start', 'End'])
        await page.getByLabel(field, { exact: true }).fill(date.toISOString().slice(0, 10));
    await page.getByLabel('Task', { exact: true }).fill('Follow up');
    await page.getByText('Add task', { exact: true }).click();
    await page.locator('[data-links] path').waitFor({ state: 'attached' });
    const tree = page.locator('[data-widget]').filter({ has: page.getByLabel('Search hierarchy') });
    assert.equal(await tree.getByText('Follow up', { exact: true }).count(), 0);
    await tree.getByText('Expand', { exact: true }).click();
    await tree.getByText('Follow up', { exact: true }).waitFor();
    await page.getByText('Next step').click();
    await page.getByText('2. Group and preview').waitFor();
    await page.getByText('Next step').click();
    await page.getByText('Queue report', { exact: true }).click();
    await page.getByText('Download queued report', { exact: true }).waitFor();
    if (process.env.TEST_DATABASE_WORKER === '1') {
        require('node:child_process').execFileSync('dotnet',
            ['bin/Debug/net10.0/SampleApp.dll', 'queue:work', '--stop-when-empty'],
            { cwd: require('node:path').resolve(__dirname, '../../samples/SampleApp'), timeout: 30000, stdio: 'inherit' });
    }
    await page.reload();
    const download = page.waitForEvent('download');
    await page.getByText('Download queued report', { exact: true }).click();
    assert.equal((await download).suggestedFilename(), 'report.xlsx');
    const manager = await admin.context.newPage();
    await manager.goto(team + '/operations');
    await manager.getByLabel('Queue translation').fill('Tinjau dokumen');
    await manager.getByText('Save translation', { exact: true }).click();
    await manager.getByText('Translation saved.').waitFor();
    await manager.getByText('Edit reports', { exact: true }).click();
    await manager.getByLabel('reports translation').fill('Laporan');
    await manager.getByText('Save translation', { exact: true }).click();
    await manager.getByRole('heading', { name: 'Laporan', exact: true }).waitFor();
    await manager.getByText('Reset translation', { exact: true }).click();
    await manager.getByRole('heading', { name: 'Document reports', exact: true }).waitFor();
    await manager.getByText('Publish team theme').click();
    await manager.getByText('Workspace default updated.').waitFor();
    await manager.getByText('Restore #1', { exact: false }).click();
    await manager.getByText('Restore #2', { exact: false }).waitFor();
    await manager.getByText('Installed plugins').waitFor();
    await manager.getByText('Disable planner for team').click();
    await manager.getByText('Enable planner for team').waitFor();
    await page.reload();
    assert.equal(await page.locator('[data-bar]').count(), 0);
    await manager.getByText('Enable planner for team').click();
    await manager.getByText('Disable planner for team').waitFor();
    await page.reload();
    await page.locator('[data-links] path').waitFor({ state: 'attached' });
    await manager.getByText('Editor support', { exact: true }).click();
    await manager.getByLabel('Support reason').fill('Investigate a missing document');
    await manager.getByLabel('Operator password').fill('preview-password-123');
    await manager.getByText('Start support').click();
    await manager.getByText('Read-only support', { exact: false }).waitFor();
    await manager.getByText('End support').click();
    await manager.getByText('Start support').waitFor();
    const tools = base + '/_tools/' + team.split('/').at(-1);
    await manager.goto(tools);
    await manager.getByText('Add field', { exact: true }).press('Enter');
    await manager.getByLabel('Private attachment').setInputFiles({
        name: 'brief.txt', mimeType: 'text/plain', buffer: Buffer.from('Brief')
    });
    await manager.getByText('Upload file', { exact: true }).click();
    await manager.getByText('brief.txt').waitFor();
    await manager.getByLabel('Comment', { exact: true }).fill('Please review');
    await manager.getByRole('combobox', { name: 'Mention' }).selectOption(String(reviewer.id));
    await manager.getByText('Post comment').click();
    await manager.locator('#comments').getByText(/Please review/).waitFor();
    await manager.locator('#builder').getByText('Publish', { exact: true }).click();
    await manager.getByText('Published revision 1').waitFor();
    await manager.locator('#rules').getByText('Simulate').click();
    await manager.locator('#rules p').filter({ hasText: /^notify$/ }).waitFor();
    await manager.locator('#rules').getByText('Publish', { exact: true }).click();
    await manager.locator('#rules').getByText('Published revision 1').waitFor();
    await page.goto(tools);
    await page.locator('#request').getByLabel('field1').fill('Mobile request');
    await page.getByText('Submit request').click();
    await page.getByText(/Saved answer/).waitFor();
    const coworker = await reviewer.context.newPage();
    await coworker.goto(tools);
    await manager.reload();
    await manager.getByLabel('answer', { exact: true }).press('Enter');
    await manager.locator('#details').filter({ hasText: 'Mobile request' }).waitFor();
    const note = coworker.getByLabel('note', { exact: true });
    await note.waitFor();
    await manager.getByLabel('note', { exact: true }).fill('Reviewed');
    await manager.getByLabel('note', { exact: true }).press('Tab');
    await manager.getByText('Notes saved.').waitFor();
    await note.fill('Stale update');
    await note.press('Tab');
    await coworker.getByText(/Conflict. Another user/).waitFor();
    await coworker.waitForFunction(() => document.querySelector('[aria-label="note"]').value === 'Reviewed');
    await coworker.close();
    await manager.close();
    await page.goto(base + '/posts/create');
    const token = await page.locator('[name="__RequestVerificationToken"]').first().getAttribute('value');
    const created = await editor.context.request.post(base + '/api/v1/teams/' + team.split('/').at(-1) + '/documents', {
        headers: { RequestVerificationToken: token, 'Idempotency-Key': 'ops-example', Accept: 'application/json' },
        data: { key: 'Order-42', category: 'Books', amount: 1000, attachment: 'YWJj' }
    });
    assert.ok(created.ok(), String(created.status()));
    const other = await reviewer.context.newPage();
    await other.goto(team + '/operations');
    assert.equal(await other.getByText('Check invoice').count(), 0);
    await other.getByRole('heading', { name: 'Tinjau dokumen' }).waitFor();
    assert.equal(await other.getByText('Publish team theme').count(), 0);
    await other.getByText('Add pending', { exact: true }).click();
    await other.getByText('Awaiting review: 1', { exact: true }).waitFor();
    await other.reload();
    await other.getByText('Awaiting review: 1', { exact: true }).waitFor();
    await other.getByText('Reset', { exact: true }).click();
    await other.getByText('Add pending', { exact: true }).waitFor();
    await other.getByLabel('Search document titles').fill('Order');
    await other.getByText('Ask', { exact: true }).click();
    await other.getByText('Preview draft').click();
    await other.getByText('Confirm draft').click();
    await other.getByText('Draft saved.').waitFor();
    await page.goto(base + '/_playground?state=empty');
    const source = require('node:fs').readFileSync(require('node:path').resolve(__dirname, '../../src/DotBlaze.DataGrid/grid.js'), 'utf8');
    await page.evaluate(async code => {
        const { mountGrid } = await import(URL.createObjectURL(new Blob([code], { type: 'text/javascript' })));
        const host = document.createElement('div');
        host.style.height = '300px';
        document.body.append(host);
        mountGrid(host, { count: 10000, columns: [{ name: 'id', locked: true }, { name: 'label' }],
            load: async (start, size) => Array.from({ length: size }, (_, i) =>
                ({ id: start + i, revision: 1, values: { id: start + i, label: 'row ' + (start + i) } })),
            save: async () => {}, onError: error => { throw error; } });
    }, source);
    const grid = page.getByRole('grid').last();
    await grid.locator('input').first().waitFor();
    assert.ok(await grid.locator('input').count() < 50);
    await grid.getByLabel('label', { exact: true }).first().press('ArrowDown');
    assert.equal(await page.evaluate(() => document.activeElement.value), 'row 1');
    await grid.evaluate(el => { el.scrollTop = 170000; });
    await grid.locator('[aria-rowindex="5001"]').waitFor();
    assert.ok(await grid.locator('input').count() < 50);
    const editorSource = require('node:fs').readFileSync(require('node:path').resolve(__dirname, '../../src/DotBlaze.FormBuilder/editor.js'), 'utf8');
    await page.evaluate(async code => {
        const { editForm } = await import(URL.createObjectURL(new Blob([code], { type: 'text/javascript' })));
        const host = document.createElement('section');
        host.id = 'builder';
        document.body.prepend(host);
        editForm(host, { fields: [], revision: 0, publish: async (fields, version) => {
            window.published = fields;
            return version + 1;
        } });
    }, editorSource);
    const builder = page.locator('#builder');
    await builder.getByText('Add field').click();
    await builder.getByText('Add field').click();
    await builder.getByText('Up').last().press('Enter');
    assert.equal(await page.evaluate(() => window.published), undefined);
    await builder.getByText('Publish', { exact: true }).click();
    assert.equal(await page.evaluate(() => window.published[0].name), 'field2');
    const automation = require('node:fs').readFileSync(require('node:path').resolve(__dirname, '../../src/DotBlaze.Automation/editor.js'), 'utf8');
    await page.evaluate(async code => {
        const { editRecipe } = await import(URL.createObjectURL(new Blob([code], { type: 'text/javascript' })));
        const host = document.createElement('section');
        host.id = 'automation';
        document.body.prepend(host);
        editRecipe(host, { revision: 0, actions: [{ name: 'notify', label: 'Notify team' }],
            simulate: async steps => steps, publish: async (_, revision) => revision + 1 });
    }, automation);
    const recipe = page.locator('#automation');
    await recipe.getByText('Add action').click();
    await recipe.getByText('Simulate').click();
    await recipe.locator('p').filter({ hasText: /^notify$/ }).waitFor();
    await recipe.getByText('Publish', { exact: true }).click();
    await recipe.getByText('Published revision 1').waitFor();
    await page.evaluate(() => caches.open('dotblaze-public-old').then(() => true));
    await page.goto(base + '/offline/index.html');
    await page.evaluate(() => navigator.serviceWorker.ready);
    await page.waitForFunction(async () => !(await caches.keys()).includes('dotblaze-public-old'));
    const manifest = await page.evaluate(async () => (await fetch('/offline/manifest.webmanifest')).json());
    assert.equal(manifest.start_url, '/offline/index.html');
    assert.equal(manifest.display, 'standalone');
    const session = await editor.context.newCDPSession(page);
    const { installabilityErrors } = await session.send('Page.getInstallabilityErrors');
    assert.deepEqual(installabilityErrors, []);
    await session.detach();
    const cachePaths = () => page.evaluate(async () => {
        const entries = await Promise.all((await caches.keys()).map(async key => (await caches.open(key)).keys()));
        return entries.flat().map(r => new URL(r.url).pathname).sort();
    });
    const assets = ['/offline/icon.svg', '/offline/index.html', '/offline/install.v1.js', '/offline/manifest.webmanifest'];
    assert.deepEqual(await cachePaths(), assets);
    await page.goto(base + '/_visit/vue');
    await page.getByText(editor.email).waitFor();
    await page.getByText('Sign out').click();
    await page.waitForURL(base + '/');
    await page.goto(base + '/login');
    await page.locator('[name="Email" i]').fill(reviewer.email);
    await page.locator('[name="Password" i]').fill('preview-password-123');
    await page.locator('[name="Password" i]').press('Enter');
    await page.waitForURL(base + '/posts');
    await page.goto(base + '/_visit/vue');
    await page.getByText(reviewer.email).waitFor();
    assert.equal(await page.getByText(editor.email).count(), 0);
    await page.goto(base + '/offline/index.html');
    await editor.context.setOffline(true);
    await page.reload();
    await page.getByText('Offline. Connect before making changes.').waitFor();
    assert.equal(await page.evaluate(async () => Boolean(await caches.match('/_visit/vue'))), false);
    for (const path of ['/_visit/vue', '/api/user', '/_live/update'])
        assert.equal(await page.evaluate(path => fetch(path).then(() => true, () => false), path), false);
    assert.deepEqual(await cachePaths(), assets);
    await editor.context.setOffline(false);
    assert.deepEqual(errors, []);
    await page.close();
    await other.close();
    console.log('Operations, SPA clients and offline guide passed.');
};
