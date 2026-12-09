const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const base = process.env.BASE_URL || 'http://localhost:5080';
(async () => {
    const browser = await chromium.launch();
    try {
        const context = await browser.newContext({ viewport: { width: 1500, height: 1100 } });
        const register = await context.request.get(base + '/register');
        const token = (await register.text()).match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
        const stamp = Date.now();
        await context.request.post(base + '/register', { form: { __RequestVerificationToken: token, Name: 'Calendar test', Email: `calendar-${stamp}@example.test`, Password: 'calendar-test-password-123', PasswordConfirmation: 'calendar-test-password-123' } });
        const bytes = fs.readFileSync(process.env.SERVER_LOG);
        const log = bytes.toString(bytes[0] === 0xff && bytes[1] === 0xfe ? 'utf16le' : 'utf8');
        const links = [...log.matchAll(/https?:\/\/[^/\s]+(\/verify-email\/[^\s"<]+)/g)];
        assert.ok(links.length);
        await context.request.get(base + links.at(-1)[1].replace(/=3D/g, '=').replace(/&amp;/g, '&'));
        const page = await context.newPage();
        const errors = []; page.on('pageerror', e => errors.push(e.message));
        const actions = [];
        page.on('request', request => { if (request.url().includes('/_live/update')) actions.push(request.postDataJSON()); });
        await page.goto(base + '/admin/appointments/create');
        const today = new Date();
        const day = `${today.getFullYear()}-${String(today.getMonth() + 1).padStart(2, '0')}-${String(today.getDate()).padStart(2, '0')}`;
        const title = `Calendar ${stamp} <img src=x onerror=alert(1)>`;
        await page.locator('[data-field=Title] input').fill(title);
        await page.locator('[data-field=StartsAt] input').fill(day + 'T09:00');
        await page.locator('[data-field=EndsAt] input').fill(day + 'T10:00');
        await page.locator('[data-field=Room] select').selectOption('room-a');
        const created = page.waitForResponse(r => r.url().includes('/_live/update') && r.request().method() === 'POST');
        await page.getByRole('button', { name: 'Create record', exact: true }).click();
        const creation = await (await created).json();
        assert.ok(creation.effects?.redirect, JSON.stringify(creation.snapshot));
        await page.waitForURL(base + '/admin/appointments');
        await page.goto(base + '/admin/calendar');
        await page.locator('.ec-event').filter({ hasText: title }).first().waitFor();
        assert.equal(await page.locator('.ec-event img').count(), 0, 'Event titles are text, not HTML');
        assert.ok(actions.some(x => x.calls?.some(c => c.method === 'CalendarFetch')), 'Range loaded through Live');
        await page.addStyleTag({ content: '*, *::before, *::after { transition: none !important; }' });
        for (const theme of ['default', 'noir', 'sharp', 'soft']) for (const dark of [false, true]) {
            const styles = await page.evaluate(({ theme, dark }) => {
                document.documentElement.dataset.fiPanelTheme = theme;
                document.documentElement.classList.toggle('dark', dark);
                const button = getComputedStyle(document.querySelector('.ec-button'));
                const probe = document.createElement('button'); probe.className = 'fi-btn'; document.body.append(probe);
                const reference = getComputedStyle(probe);
                const calendar = getComputedStyle(document.querySelector('.ec'));
                const result = { background: button.backgroundColor, text: button.color, radius: button.borderRadius, reference: { background: reference.backgroundColor, text: reference.color, radius: reference.borderRadius }, surface: calendar.getPropertyValue('--ec-bg-color').trim() };
                probe.remove(); return result;
            }, { theme, dark });
            assert.equal(styles.background, styles.reference.background, `${theme}/${dark}: toolbar surface`);
            assert.equal(styles.text, styles.reference.text, `${theme}/${dark}: toolbar text`);
            assert.equal(styles.radius, styles.reference.radius, `${theme}/${dark}: toolbar radius`);
            assert.ok(styles.surface);
        }
        await page.evaluate(() => { document.documentElement.dataset.fiPanelTheme = 'default'; document.documentElement.classList.remove('dark'); });
        for (const name of ['Week', 'Day', 'List', 'Resources', 'Timeline week', 'Month']) {
            await page.getByRole('button', { name, exact: true }).click();
            await page.waitForFunction(() => !document.querySelector('[data-calendar-host]').hasAttribute('aria-busy'));
            await page.locator('.ec-event').filter({ hasText: title }).first().waitFor();
        }
        for (const button of await page.locator('.ec-toolbar button.ec-button').all()) {
            assert.ok(await button.getAttribute('aria-label'));
            assert.equal(await button.getAttribute('title'), await button.getAttribute('aria-label'));
            assert.equal(await button.evaluate(el => getComputedStyle(el).fontSize), '0px');
            assert.notEqual(await button.evaluate(el => getComputedStyle(el, '::before').maskImage), 'none');
        }
        const layout = await page.evaluate(() => {
            const toolbar = document.querySelector('.ec-toolbar').getBoundingClientRect();
            const title = document.querySelector('.ec-title').getBoundingClientRect();
            return {
                titleOffset: Math.abs(title.x + title.width / 2 - toolbar.x - toolbar.width / 2),
                gaps: [...document.querySelectorAll('.ec-button-group')].flatMap(group => {
                    const buttons = [...group.querySelectorAll('button')].map(el => el.getBoundingClientRect());
                    return buttons.slice(1).filter((rect, i) => rect.y === buttons[i].y).map((rect, i) => rect.x - buttons[i].right);
                }),
                icons: [...document.querySelectorAll('.db-calendar-icon-button')].map(el => {
                    const style = getComputedStyle(el, '::before');
                    return { position: style.position, left: style.left, right: style.right, top: style.top, bottom: style.bottom, gap: getComputedStyle(el).gap };
                })
            };
        });
        assert.ok(layout.titleOffset < 2, 'Toolbar title is centered independently of button groups');
        assert.ok(layout.gaps.length && layout.gaps.every(gap => gap >= 7), 'Grouped controls have breathing room');
        assert.ok(layout.icons.every(icon => icon.position === 'absolute' && icon.left === icon.right && icon.top === icon.bottom && icon.gap === '0px'), 'Icons are centered without text-node flex gaps');
        // A real pointer drag, not calling the handler directly.
        const event = page.locator('.ec-event').filter({ hasText: title }).first();
        const start = await event.boundingBox();
        const next = new Date(today); next.setDate(next.getDate() + 1);
        const nextDay = `${next.getFullYear()}-${String(next.getMonth() + 1).padStart(2, '0')}-${String(next.getDate()).padStart(2, '0')}`;
        const target = await page.locator(`.ec-day:has(time[datetime="${nextDay}"])`).boundingBox();
        const changeResponse = page.waitForResponse(r => r.url().includes('/_live/update') && r.request().postDataJSON()?.calls?.some(c => c.method === 'CalendarInteract' && c.params[0] === 'change'));
        await page.mouse.move(start.x + start.width / 2, start.y + start.height / 2); await page.mouse.down();
        await page.mouse.move(target.x + target.width / 2, target.y + target.height / 2, { steps: 20 }); await page.mouse.up();
        const moved = await changeResponse;
        assert.equal(moved.status(), 200);
        const movedJson = await moved.json();
        assert.equal(movedJson.effects.dispatches.find(d => d.name === 'panel-calendar-response').data.accepted, true, JSON.stringify(moved.request().postDataJSON()));
        const proposed = moved.request().postDataJSON().calls.find(c => c.method === 'CalendarInteract').params[1];
        assert.equal(proposed.start.slice(0, 10), nextDay, JSON.stringify(proposed));
        await page.waitForFunction(() => !document.querySelector('[data-calendar-host]').hasAttribute('aria-busy'));
        const reloaded = page.waitForResponse(r => r.url().includes('/_live/update') && r.request().postDataJSON()?.calls?.some(c => c.method === 'CalendarFetch'));
        await page.reload();
        const reloadJson = await (await reloaded).json();
        const persisted = reloadJson.effects.dispatches.find(d => d.name === 'panel-calendar-response').data.events.find(e => e.title === title);
        assert.equal(persisted.start.slice(0, 10), nextDay);
        await page.locator('.ec-event').filter({ hasText: title }).first().waitFor();
        const weekFetch = page.waitForResponse(r => r.url().includes('/_live/update') && r.request().postDataJSON()?.calls?.some(c => c.method === 'CalendarFetch'));
        await page.getByRole('button', { name: 'Week', exact: true }).click();
        await weekFetch;
        await page.waitForFunction(() => !document.querySelector('[data-calendar-host]').hasAttribute('aria-busy'));
        // The moved event can cross into next week at a week boundary.
        if (today.getDay() === 0) await page.locator('button.ec-next').click();
        const handle = page.locator('.ec-event').filter({ hasText: title }).locator('.ec-resizer').last();
        await handle.scrollIntoViewIfNeeded();
        const box = await handle.boundingBox();
        const resizedResponse = page.waitForResponse(r => r.url().includes('/_live/update') && r.request().postDataJSON()?.calls?.some(c => c.method === 'CalendarInteract' && c.params[1]?.kind === 'resize'));
        await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2); await page.mouse.down();
        await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2 + 48, { steps: 15 }); await page.mouse.up();
        const resized = await resizedResponse;
        assert.equal(resized.status(), 200);
        assert.equal((await resized.json()).effects.dispatches.find(d => d.name === 'panel-calendar-response').data.accepted, true);
        const resizeChange = resized.request().postDataJSON().calls.find(c => c.method === 'CalendarInteract').params[1];
        assert.ok(resizeChange.end > proposed.end, 'Resize extends the event');
        await page.waitForFunction(() => !document.querySelector('[data-calendar-host]').hasAttribute('aria-busy'));
        // A server-rejected resize must revert rather than retaining an unsaved duration.
        const beforeReject = await page.locator('.ec-event').filter({ hasText: title }).first().boundingBox();
        await page.route('**/_live/update', async route => {
            const call = route.request().postDataJSON().calls?.find(c => c.method === 'CalendarInteract' && c.params[0] === 'change');
            if (!call) return route.continue();
            await route.fulfill({ json: { html: null, effects: { dispatches: [{ name: 'panel-calendar-response', data: { requestId: call.params[2], accepted: false } }] } } });
        }, { times: 1 });
        const rejectHandle = await page.locator('.ec-event').filter({ hasText: title }).locator('.ec-resizer').last().boundingBox();
        await page.mouse.move(rejectHandle.x + rejectHandle.width / 2, rejectHandle.y + rejectHandle.height / 2); await page.mouse.down();
        await page.mouse.move(rejectHandle.x + rejectHandle.width / 2, rejectHandle.y + rejectHandle.height / 2 + 48, { steps: 15 }); await page.mouse.up();
        await page.getByText('This change was not saved. Your previous event is unchanged.').waitFor();
        const afterReject = await page.locator('.ec-event').filter({ hasText: title }).first().boundingBox();
        assert.ok(Math.abs(beforeReject.height - afterReject.height) < 2, 'Rejected resize reverts');
        // A failed fetch shows a recoverable error, not stale events in the new range.
        await page.route('**/_live/update', route => route.fulfill({ status: 503, body: 'Test unavailable' }), { times: 1 });
        await page.locator('button.ec-next').click();
        await page.locator('[data-calendar-retry]').waitFor({ state: 'visible' });
        assert.equal(await page.locator('.ec-event').count(), 0);
        await page.locator('[data-calendar-retry]').click();
        await page.locator('[data-calendar-retry]').waitFor({ state: 'hidden' });
        assert.deepEqual(errors, []);
        console.log('Calendar: create, escaped titles, six views, four light/dark themes, drag persistence, resize and failed-fetch retry passed.');
    } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
