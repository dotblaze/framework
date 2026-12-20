const fs = require('node:fs');
const assert = require('node:assert/strict');
const base = process.env.BASE_URL ?? 'http://127.0.0.1:5077';

module.exports = async function register(browser, name) {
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
};
