const assert = require('node:assert/strict');
const { tag, unmatched } = require('./index');
assert.equal(tag('/src/DotBlaze.UI/components/card.blade.html'), 'x-ui.card');
assert.equal(tag('/app/resources/views/components/admin/user.blade.html'), 'x-admin.user');
assert.deepEqual(unmatched('<x-card><live:form /></x-card>'), []);
assert.equal(unmatched('<x-card><x-')[0].tag, 'x-card');
const { packageViews } = require('./index');
const paths = packageViews({ libraries: {
    demo: { type: 'package', path: 'demo/1.0.0', files: [
        'tools/dotblaze/views/vendor/courier/components/alert.blade.html',
        'tools/dotblaze/views/components/ui/button.blade.html',
        'tools/dotblaze/views/components/../secret.blade.html'
    ] }
} });
assert.deepEqual(paths.map(p => p.name), ['x-courier::alert', 'x-ui.button']);
