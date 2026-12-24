// The output of wayfinder:generate for the sample application (WAYFINDER_DIR): it must compile in strict mode and make the right addresses.
const { spawnSync } = require('node:child_process');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const dir = path.resolve(process.env.WAYFINDER_DIR);

fs.writeFileSync(path.join(dir, 'use.ts'), `
import { show, update, index } from './actions/SampleApp/Controllers/PostController';
import { login } from './routes';
import { destroy } from './routes/passkeys';
import { setBaseUrl } from './wayfinder';
const post = { id: 7, title: 'Hi' };
export const results: unknown[] = [
    show(7), show.url(post), show.url({ post }), show.url([7]), show.url({ post: 'a b/c' }), update(7).method, update.patch(7), login().url, destroy({ id: 3 }),
    index.url({ query: { page: 2, tag: ['a', 'b'], none: null }, fragment: 'x y' }),
];
setBaseUrl('https://example.test/');
results.push(show.url(7));
// @ts-expect-error the parameter is required
export const missing = () => show();
// @ts-expect-error the route has no such method
export const method = () => show.post(7);
// @ts-expect-error this object has no id
export const model = () => show({ title: 'x' });
`);
const files = fs.readdirSync(dir, { recursive: true }).filter(f => f.endsWith('.ts')).map(f => path.join(dir, f));
const tsc = (...args) => {
    const { status } = spawnSync(process.execPath, [require.resolve('typescript/bin/tsc'), '--strict', '--noUnusedLocals', '--target', 'es2022', ...args], { stdio: 'inherit' });
    assert.equal(status, 0, 'TypeScript reported errors.');
};
tsc('--noEmit', '--module', 'esnext', '--moduleResolution', 'bundler', ...files);
const out = path.join(dir, 'out');
tsc('--module', 'nodenext', '--moduleResolution', 'nodenext', '--outDir', out, path.join(dir, 'use.ts'));

const { results, missing } = require(path.join(out, 'use.js'));
assert.deepEqual(results, [
    { url: '/posts/7', method: 'get' }, '/posts/7', '/posts/7', '/posts/7', '/posts/a%20b%2Fc', 'put', { url: '/posts/7', method: 'patch' }, '/login',
    { url: '/user/passkeys/3', method: 'delete' }, '/posts?page=2&tag=a&tag=b#x%20y', 'https://example.test/posts/7',
]);
assert.throws(missing, /'post' is missing/);
console.log(`Wayfinder passed: ${files.length} files.`);
