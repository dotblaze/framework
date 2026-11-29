// Maintainer-only: npm ci --ignore-scripts && npm run build. Applications receive these files through NuGet.
const fs = require('node:fs');
const path = require('node:path');
const assets = path.join(__dirname, 'assets/vendor');
fs.mkdirSync(assets, { recursive: true });
const files = {
  'quill/dist/quill.js': 'quill.js', 'quill/dist/quill.snow.css': 'quill.css',
  'dompurify/dist/purify.min.js': 'purify.js',
  'marked/lib/marked.umd.js': 'marked.js', 'turndown/dist/turndown.js': 'turndown.js',
  'chart.js/dist/chart.umd.min.js': 'chart.js',
  'flatpickr/dist/flatpickr.min.js': 'flatpickr.js', 'flatpickr/dist/flatpickr.min.css': 'flatpickr.css',
  'sortablejs/Sortable.min.js': 'sortable.js',
};
for (const [source, target] of Object.entries(files)) {
  const content = fs.readFileSync(path.join(__dirname, 'node_modules', source), 'utf8').replace(/\/\/# sourceMappingURL=.*$/gm, '').replace(/\/\*# sourceMappingURL=.*?\*\//gs, '');
  fs.writeFileSync(path.join(assets, target), content);
}
const licenses = ['marked/LICENSE', 'turndown/LICENSE', 'quill/LICENSE', 'dompurify/LICENSE', 'dompurify/LICENSE-MPL', 'chart.js/LICENSE.md', '@kurkle/color/LICENSE', 'flatpickr/LICENSE.md', 'sortablejs/LICENSE', 'parchment/LICENSE', 'quill-delta/LICENSE', 'eventemitter3/LICENSE', 'lodash-es/LICENSE', 'lodash.isequal/LICENSE', 'fast-diff/LICENSE'];
fs.writeFileSync(path.join(assets, 'LICENSES.txt'), licenses.map(file => `===== ${file} =====\n${fs.readFileSync(path.join(__dirname, 'node_modules', file), 'utf8')}`).join('\n\n'));
const sample = path.resolve(__dirname, '../../samples/SampleApp/wwwroot/vendor/ui');
fs.mkdirSync(sample, { recursive: true });
for (const file of fs.readdirSync(assets)) fs.copyFileSync(path.join(assets, file), path.join(sample, file));
console.log('Built pinned vendor assets and notices for NuGet and SampleApp');
