const vscode = require('vscode');
const { tag, unmatched, packageViews } = require('./index');

exports.activate = context => {
    const selector = { scheme: 'file', pattern: '**/*.blade.html' };
    const diagnostics = vscode.languages.createDiagnosticCollection('dotblaze');
    const files = new Map();
    const update = uri => {
        const name = tag(uri.fsPath);
        if (name) files.set(uri.toString(), { name, uri });
    };
    const pattern = '**/components/**/*.blade.html';
    const watcher = vscode.workspace.createFileSystemWatcher(pattern);
    vscode.workspace.findFiles(pattern, '**/{bin,obj,node_modules}/**', 5000).then(list => list.forEach(update));
    const packages = new Map();
    const assets = '**/obj/project.assets.json';
    const restored = vscode.workspace.createFileSystemWatcher(assets);
    const readAssets = async uri => {
        if (!vscode.workspace.isTrusted || uri.scheme !== 'file') return;
        const folder = vscode.workspace.getWorkspaceFolder(uri);
        const key = uri.toString();
        try {
            const json = JSON.parse(Buffer.from(await vscode.workspace.fs.readFile(uri)).toString('utf8'));
            const roots = Object.keys(json.packageFolders || {}).filter(p => !/^[/\\]{2}/.test(p));
            const views = [];
            for (const entry of packageViews(json)) {
                for (const root of roots) {
                    const file = vscode.Uri.joinPath(vscode.Uri.file(root), entry.relative);
                    try {
                        await vscode.workspace.fs.stat(file);
                        views.push({ name: entry.name, uri: file, folder });
                        break;
                    } catch { /* Try a fallback package folder. */ }
                }
            }
            packages.set(key, views);
        } catch { packages.delete(key); }
    };
    const scan = () => vscode.workspace.findFiles(assets, '**/{bin,node_modules}/**', 100)
        .then(list => list.forEach(readAssets));
    scan();
    context.subscriptions.push(restored, restored.onDidCreate(readAssets), restored.onDidChange(readAssets),
        restored.onDidDelete(uri => packages.delete(uri.toString())), vscode.workspace.onDidGrantWorkspaceTrust(scan));
    const check = doc => {
        if (!vscode.languages.match(selector, doc)) return;
        diagnostics.set(doc.uri, unmatched(doc.getText()).map(m => new vscode.Diagnostic(
            new vscode.Range(doc.positionAt(m.offset), doc.positionAt(m.offset + m.length)),
            'Unmatched ' + m.tag, vscode.DiagnosticSeverity.Warning)));
    };
    vscode.workspace.textDocuments.forEach(check);
    const local = doc => {
        const root = vscode.workspace.getWorkspaceFolder(doc.uri);
        if (!root) return [];
        const all = [...files.values(), ...[...packages.values()].flat()]
            .filter(f => (f.folder || vscode.workspace.getWorkspaceFolder(f.uri)) === root);
        return [...new Map(all.map(f => [f.uri.toString(), f])).values()];
    };
    context.subscriptions.push(diagnostics, watcher, watcher.onDidCreate(update),
        watcher.onDidDelete(uri => files.delete(uri.toString())),
        vscode.workspace.onDidOpenTextDocument(check),
        vscode.workspace.onDidCloseTextDocument(doc => diagnostics.delete(doc.uri)),
        vscode.workspace.onDidChangeTextDocument(e => check(e.document)),
        vscode.languages.registerCompletionItemProvider(selector, {
            provideCompletionItems(doc) {
                return [...new Set([...local(doc).map(f => f.name), '@if', '@foreach', '@section', '@extends',
                    'live:model', 'live:click', 'live:submit', 'live:key', 'live:loading'])]
                    .map(value => new vscode.CompletionItem(value, vscode.CompletionItemKind.Keyword));
            }
        }, '<', '@', ':'),
        vscode.languages.registerDefinitionProvider(selector, {
            provideDefinition(doc, pos) {
                const range = doc.getWordRangeAtPosition(pos, /x-[\w.:-]+/);
                if (!range) return [];
                return local(doc).filter(f => f.name === doc.getText(range))
                    .map(f => new vscode.Location(f.uri, new vscode.Position(0, 0)));
            }
        }));
};
