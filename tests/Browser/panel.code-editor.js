const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const path = require('node:path');
(async () => {
    const browser = await chromium.launch();
    try {
        const page = await browser.newPage();
        const errors = []; page.on('pageerror', e => errors.push(e.message));
        await page.route('http://editor.test/**', route => {
            if (route.request().url().endsWith('/custom.js')) return route.fulfill({ contentType: 'text/javascript', body: 'export default ({view,state,language}) => [view.EditorView.contentAttributes.of({"data-custom-language":"loaded"}), state.EditorState.tabSize.of(8), language.StreamLanguage.define({token(stream) {stream.skipToEnd(); return "keyword"}})]' });
            if (route.request().url().endsWith('/bad.js')) return route.fulfill({ status: 404, body: '' });
            return route.fulfill({ contentType: 'text/html', body: '<!doctype html><html><body><form><div class="fi-fo-field"><label for="Code">Code</label><div class="fi-fo-code-editor" data-fi-field="code" data-language="json" data-label="Code" data-wrap="false"><textarea id="Code" name="Code" class="fi-fo-code-editor-input" data-fi-code-state>{"a":1}</textarea><div data-fi-code-host><span data-fi-code-loading role="status">Loading</span><span data-fi-code-error role="alert"></span></div></div></div></form></body></html>' });
        });
        await page.goto('http://editor.test/');
        await page.addStyleTag({ path: path.resolve(__dirname, '../../src/DotBlaze.Panel/assets/panel.bundle.css') });
        await page.addScriptTag({ path: path.resolve(__dirname, '../../src/DotBlaze.Panel/assets/components.js') });
        const content = page.locator('.cm-content');
        await page.waitForSelector('.cm-line span');
        await content.fill('{\n "b": 2\n}');
        assert.equal(await page.locator('textarea').inputValue(), '{\n "b": 2\n}');
        assert.equal(await page.evaluate(() => new FormData(document.querySelector('form')).get('Code')), '{\n "b": 2\n}');
        await page.evaluate(() => { document.querySelector('textarea').value = 'server update'; DotBlazeForms.scan(); });
        assert.equal(await content.innerText(), 'server update');
        await page.evaluate(() => { const a = document.querySelector('textarea'); a.readOnly = true; DotBlazeForms.scan(); });
        await content.click(); await page.keyboard.type('blocked');
        assert.equal(await page.locator('textarea').inputValue(), 'server update');
        await page.evaluate(() => { const a = document.querySelector('textarea'); a.readOnly = false; a.disabled = true; DotBlazeForms.scan(); });
        assert.equal(await content.getAttribute('contenteditable'), 'false');
        await page.evaluate(() => { document.querySelector('textarea').disabled = false; document.querySelector('[data-fi-field]').dataset.wrap = 'true'; DotBlazeForms.scan(); });
        assert.ok((await content.getAttribute('class')).includes('cm-lineWrapping'));
        const examples = { cpp: 'int main() { return 0; }', css: 'a { color: red; }', go: 'package main', html: '<div>Hello</div>', java: 'class Hello {}', javascript: 'const x = true;', json: '{"a":1}', markdown: '# Heading', php: '<?php echo "Hi";', python: 'def test(): return True', sql: 'SELECT * FROM users;', xml: '<root/>', yaml: 'name: value' };
        for (const [name, text] of Object.entries(examples)) {
            await page.evaluate(({ name, text }) => { document.querySelector('[data-fi-field]').dataset.language = name; document.querySelector('textarea').value = text; DotBlazeForms.scan(); }, { name, text });
            await page.waitForFunction(() => document.querySelector('[data-fi-code-loading]').hidden && document.querySelector('.cm-line span'));
            assert.equal(await page.locator('[data-fi-code-error]').innerText(), '');
        }
        await page.evaluate(() => { document.querySelector('[data-fi-field]').dataset.language = ''; DotBlazeForms.scan(); });
        assert.equal(await page.locator('.cm-line span').count(), 0);
        await page.evaluate(() => { document.querySelector('[data-fi-field]').dataset.language = '/custom.js'; DotBlazeForms.scan(); });
        await page.waitForSelector('[data-custom-language="loaded"]');
        await page.evaluate(() => { document.querySelector('[data-fi-field]').dataset.language = '/bad.js'; DotBlazeForms.scan(); });
        await page.waitForFunction(() => document.querySelector('[data-fi-code-error]').textContent.includes('plain text'));
        assert.equal(await page.locator('textarea').inputValue(), 'name: value');
        await content.fill('still editable');
        assert.equal(await page.locator('textarea').inputValue(), 'still editable');
        assert.deepEqual(errors, []);
        console.log('CodeMirror: 13 languages, plain text, native state, server sync, readonly/disabled, wrap, custom module and safe failure passed.');
    } finally { await browser.close(); }
})().catch(e => { console.error(e); process.exitCode = 1; });
