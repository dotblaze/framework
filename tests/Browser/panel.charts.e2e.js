const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const base = process.env.BASE_URL || 'http://127.0.0.1:5077';
(async () => {
    const browser = await chromium.launch();
    try {
        const context = await browser.newContext({ viewport: { width: 1500, height: 1050 } });
        const register = await context.request.get(base + '/register');
        const token = (await register.text()).match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
        await context.request.post(base + '/register', { form: { __RequestVerificationToken: token, Name: 'Chart test', Email: `chart-${Date.now()}@example.test`, Password: 'chart-test-password-123', PasswordConfirmation: 'chart-test-password-123' } });
        const bytes = fs.readFileSync(process.env.SERVER_LOG), log = bytes.toString(bytes[0] === 0xff && bytes[1] === 0xfe ? 'utf16le' : 'utf8');
        const links = [...log.matchAll(/https?:\/\/[^/\s]+(\/verify-email\/[^\s"<]+)/g)];
        await context.request.get(base + links.at(-1)[1].replace(/=3D/g, '=').replace(/&amp;/g, '&'));
        const page = await context.newPage(), errors = [];
        page.on('pageerror', e => { errors.push(e.message); console.error(e.message); });
        page.on('console', m => { if (m.type() === 'error') console.error(m.text()); });
        const assertResizeContainment = async () => {
            assert.ok(await page.locator('[data-chart-host]').first().evaluate(host => {
                const originalStyle = host.getAttribute('style');
                try {
                    // Force a shrink at the viewport edge and measure before ResizeObserver can run.
                    host.style.position = 'fixed';
                    host.style.right = '10px';
                    host.style.width = '100px';
                    return DotBlazeCharts.get(host).getWidth() > host.clientWidth
                        && document.documentElement.scrollWidth <= innerWidth;
                } finally { host.setAttribute('style', originalStyle ?? ''); }
            }), 'Pixel-sized chart children stay contained before the resize callback');
        };
        await page.goto(base + '/admin/charts');
        await page.waitForFunction(() => window.DotBlazeCharts?.get(document.querySelector('[data-chart-host]')));
        assert.equal(await page.evaluate(() => typeof window.Chart), 'undefined', 'Default charts do not load Chart.js');
        assert.equal(await page.locator('.fi-wi-chart-filter select').inputValue(), 'area');
        assert.equal(await page.locator('.fi-wi-chart-filter option[selected]').count(), 1);
        const choices = await page.locator('.fi-wi-chart-filter option').evaluateAll(items => items.map(item => item.value));
        assert.equal(choices.length, 24);
        for (const type of choices) {
            if (await page.locator('.fi-wi-chart-filter select').inputValue() !== type) {
                const response = page.waitForResponse(r => r.url().includes('/_live/update') && r.request().method() === 'POST');
                await page.locator('.fi-wi-chart-filter select').selectOption(type); await response;
            }
            await page.waitForFunction(type => JSON.parse(document.querySelector('[data-fi-chart]').textContent).type === type, type);
            await page.waitForFunction(() => { const el = document.querySelector('[data-chart-host]'); return DotBlazeCharts.get(el)?.getOption().series?.length && document.querySelector('[data-chart-error]').textContent === ''; }).catch(async e => { console.error(await page.locator('[data-chart-error]').textContent()); throw e; });
            if (['gauge','sankey','tree','graph','heatmap'].includes(type)) await page.waitForFunction(type => DotBlazeCharts.get(document.querySelector('[data-chart-host]'))?.getOption().series[0]?.type === type, type);
            const state = await page.evaluate(() => {
                const chart = DotBlazeCharts.get(document.querySelector('[data-chart-host]'));
                return { series: chart.getOption().series.map(s => ({ type: s.type, count: s.data.length })), marks: chart.getZr().storage.getDisplayList().length, height: chart.getHeight() };
            });
            if (['gauge','sankey','tree','graph','heatmap'].includes(type)) assert.equal(state.series[0].type, type);
            if (['sankey','graph'].includes(type)) assert.ok((await page.locator('.fi-chart-data').textContent()).includes('Links (source, target, value)'));
            assert.ok(state.series.every(series => series.count > 0), type + ': data');
            assert.ok(state.marks > 3, type + ': rendered marks');
            assert.ok(state.height > 100, type + ': visible size');
            assert.ok(await page.locator('.fi-chart-data tbody tr').count(), type + ': accessible table');
            if (process.env.CHART_SCREENSHOT_DIR) await page.locator('.fi-wi-chart').screenshot({ path: `${process.env.CHART_SCREENSHOT_DIR}/${type}.png` });
        }
        for (const theme of ['default','noir','sharp','soft']) for (const dark of [false,true]) {
            await page.evaluate(({theme,dark}) => { document.documentElement.dataset.fiPanelTheme = theme; document.documentElement.classList.toggle('dark',dark); }, {theme,dark});
            await page.waitForFunction(dark => {
                const color = DotBlazeCharts.get(document.querySelector('[data-chart-host]')).getOption().color[0];
                return color === (dark ? '#338ced' : '#257de0');
            }, dark);
        }
        await assertResizeContainment();
        const width = await page.evaluate(() => DotBlazeCharts.get(document.querySelector('[data-chart-host]')).getWidth());
        await page.setViewportSize({ width: 700, height: 950 });
        await page.waitForFunction(width => DotBlazeCharts.get(document.querySelector('[data-chart-host]')).getWidth() < width, width);
        await page.evaluate(() => { window.oldChart = DotBlazeCharts.get(document.querySelector('[data-chart-host]')); document.querySelector('.fi-wi-chart').remove(); });
        await page.waitForFunction(() => window.oldChart.isDisposed());
        await page.goto(base + '/admin');
        await page.waitForFunction(() => DotBlazeCharts.get(document.querySelector('[data-chart-host]')));
        await page.locator('.fi-wi-chart-filter select').selectOption('month');
        await page.waitForFunction(() => DotBlazeCharts.get(document.querySelector('[data-chart-host]'))?.getOption().xAxis[0].data.length === 30);
        await page.goto(base + '/components');
        await page.waitForFunction(() => DotBlazeCharts.get(document.querySelector('[data-chart-host]')));
        await assertResizeContainment();
        await page.setViewportSize({ width: 1500, height: 1050 });
        await page.goto(base + '/ui');
        await page.waitForFunction(() => DotBlazeCharts.get(document.querySelector('[data-chart-host]')));
        await assertResizeContainment();
        await page.goto(base + '/admin/chartjs-example');
        await page.waitForFunction(() => document.querySelector('sample-chartjs')?.chart?.data.datasets[0].data.length === 3);
        assert.equal(await page.evaluate(() => typeof window.Chart), 'undefined', 'Chart.js stays module-local');
        assert.equal(await page.locator('sample-chartjs tbody tr').count(), 3);
        await page.evaluate(() => { window.customChart = document.querySelector('sample-chartjs').chart; document.querySelector('sample-chartjs').remove(); });
        assert.equal(await page.evaluate(() => window.customChart.canvas === null), true, 'Custom Chart.js is disposed');
        assert.deepEqual(errors, []);
        console.log('ECharts: all 24 types, Live filters, tables, themes, responsive resize, standalone and disposal passed.');
    } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
