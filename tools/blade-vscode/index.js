function tag(path) {
    const parts = path.replaceAll('\\', '/').match(/\/components\/(.+)\.blade\.html$/i);
    if (!parts) return null;
    const vendor = path.replaceAll('\\', '/').match(/\/views\/vendor\/([\w.-]+)\/components\//i);
    const prefix = vendor ? vendor[1].toLowerCase() + '::' : /DotBlaze\.UI[/\\]components[/\\]/i.test(path) ? 'ui.' : '';
    return 'x-' + prefix + parts[1].replaceAll('/', '.').toLowerCase();
}

function unmatched(text) {
    const stack = [], errors = [];
    for (const match of text.matchAll(/<(\/?)(x-[\w.:-]+|live:[\w.-]+)\b(?:[^>"']|"[^"]*"|'[^']*')*>/g)) {
        if (match[0].endsWith('/>')) continue;
        if (!match[1]) stack.push(match);
        else if (stack.at(-1)?.[2] === match[2]) stack.pop();
        else errors.push(match);
    }
    return [...errors, ...stack].map(m => ({ offset: m.index, length: m[0].length, tag: m[2] }));
}
// Read only the paths listed in NuGet's restore output. Never load package code.
function packageViews(assets) {
    const entries = [];
    for (const lib of Object.values(assets.libraries || {})) {
        if (lib.type !== 'package' || !/^[\w.-]+\/[\w.+-]+$/.test(lib.path) ||
            lib.path.split('/').some(part => part === '.' || part === '..')) continue;
        for (const file of lib.files || []) {
            if (!/^tools\/dotblaze\/views\/(?:vendor\/[\w.-]+\/)?components\/[\w./-]+\.blade\.html$/i.test(file) ||
                file.split('/').includes('..')) continue;
            entries.push({ name: tag('/' + file), relative: lib.path + '/' + file });
            if (entries.length === 5000) return entries;
        }
    }
    return entries;
}
module.exports = { tag, unmatched, packageViews };
