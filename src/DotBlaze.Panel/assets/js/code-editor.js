import { basicSetup } from 'codemirror';
import * as state from '@codemirror/state';
import * as view from '@codemirror/view';
import * as language from '@codemirror/language';
import { cpp } from '@codemirror/lang-cpp';
import { css } from '@codemirror/lang-css';
import { go } from '@codemirror/lang-go';
import { html } from '@codemirror/lang-html';
import { java } from '@codemirror/lang-java';
import { javascript } from '@codemirror/lang-javascript';
import { json } from '@codemirror/lang-json';
import { markdown } from '@codemirror/lang-markdown';
import { php } from '@codemirror/lang-php';
import { python } from '@codemirror/lang-python';
import { sql } from '@codemirror/lang-sql';
import { xml } from '@codemirror/lang-xml';
import { yaml } from '@codemirror/lang-yaml';

const languages = { cpp, css, go, html, java, javascript, json, markdown, php, python, sql, xml, yaml };
export function codeEditor(root) {
    const area = () => root.querySelector('[data-fi-code-state]');
    const host = root.querySelector('[data-fi-code-host]');
    const loading = host.querySelector('[data-fi-code-loading]'), error = host.querySelector('[data-fi-code-error]');
    const syntax = new state.Compartment(), settings = new state.Compartment();
    let editor, destroyed = false, revision = 0, currentLanguage, currentSettings, fromServer = false;
    const settingsKey = () => JSON.stringify([area().disabled, area().readOnly, area().required, area().getAttribute('aria-invalid'), area().getAttribute('aria-describedby'), root.dataset.wrap]);
    const settingsExtensions = () => [
        state.EditorState.readOnly.of(area().readOnly || area().disabled),
        view.EditorView.editable.of(!area().disabled),
        root.dataset.wrap === 'true' ? view.EditorView.lineWrapping : [],
        view.EditorView.contentAttributes.of({ role: 'textbox', 'aria-label': root.dataset.label, 'aria-multiline': 'true',
            'aria-readonly': String(area().readOnly || area().disabled), 'aria-disabled': String(area().disabled),
            'aria-required': String(area().required), 'aria-invalid': area().getAttribute('aria-invalid') || 'false',
            'aria-describedby': area().getAttribute('aria-describedby') || '', tabindex: area().disabled ? '-1' : '0' }),
    ];
    async function loadLanguage() {
        const name = root.dataset.language || '', version = ++revision;
        currentLanguage = name; error.textContent = ''; loading.hidden = false;
        try {
            const extension = !name ? [] : Object.hasOwn(languages, name) ? languages[name]() : await (await import(/* @vite-ignore */ name)).default({ language, state, view });
            if (destroyed || version !== revision) return;
            editor.dispatch({ effects: syntax.reconfigure(extension) });
            loading.hidden = true;
        } catch (e) {
            if (destroyed || version !== revision) return;
            editor.dispatch({ effects: syntax.reconfigure([]) });
            error.textContent = 'Syntax highlighting could not be loaded. You can still edit plain text.';
        }
    }
    editor = new view.EditorView({
        parent: host,
        state: state.EditorState.create({ doc: area().value, extensions: [basicSetup, syntax.of([]), settings.of(settingsExtensions()),
            state.EditorState.transactionFilter.of(tr => !fromServer && tr.docChanged && area().maxLength >= 0 && tr.newDoc.length > area().maxLength ? [] : tr),
            view.EditorView.updateListener.of(update => {
                if (!update.docChanged || fromServer) return;
                const input = area(); input.value = update.state.doc.toString();
                input.dispatchEvent(new Event('input', { bubbles: true }));
                input.dispatchEvent(new Event('change', { bubbles: true }));
            }),
            view.EditorView.domEventHandlers({ blur() { area().dispatchEvent(new FocusEvent('focusout', { bubbles: true })); } }),
        ] }),
    });
    const onLabel = event => { if (event.target.closest('label')?.htmlFor === area().id) { event.preventDefault(); if (!area().disabled) editor.focus(); } };
    const wrapper = root.closest('.fi-fo-field'); wrapper?.addEventListener('click', onLabel);
    const onInvalid = event => { event.preventDefault(); editor.focus(); };
    root.addEventListener('invalid', onInvalid, true);
    root.classList.add('fi-code-ready');
    // Keep a real form control for native POST and Live state, outside the ignored editor DOM.
    area().tabIndex = -1; area().setAttribute('aria-hidden', 'true');
    currentSettings = settingsKey(); loadLanguage();
    if (area().autofocus && !area().disabled) editor.focus();
    return {
        sync() {
            root.classList.add('fi-code-ready'); area().tabIndex = -1; area().setAttribute('aria-hidden', 'true');
            const value = area().value;
            if (editor.state.doc.toString() !== value) {
                fromServer = true;
                try { editor.dispatch({ changes: { from: 0, to: editor.state.doc.length, insert: value }, annotations: state.Transaction.addToHistory.of(false) }); }
                finally { fromServer = false; }
            }
            if (settingsKey() !== currentSettings) { currentSettings = settingsKey(); editor.dispatch({ effects: settings.reconfigure(settingsExtensions()) }); }
            if ((root.dataset.language || '') !== currentLanguage) loadLanguage();
        },
        destroy() { destroyed = true; revision++; wrapper?.removeEventListener('click', onLabel); root.removeEventListener('invalid', onInvalid, true); editor.destroy(); },
    };
}
