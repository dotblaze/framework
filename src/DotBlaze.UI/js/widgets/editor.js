import { states, all, blocked, emit, destroy } from "./shared.js";

const clean = html => DOMPurify.sanitize(html, { ALLOWED_TAGS: ['p','br','strong','em','s','del','a','ul','ol','li','h1','h2','h3','blockquote','pre','code','span'], ALLOWED_ATTR: ['href','target','rel','class','data-list'], ALLOW_DATA_ATTR: false });
// HTML is an internal rendering format only; form values and Live state stay Markdown.
const markdownHtml = value => clean(marked.parse(value, { async: false, gfm: true })).replace(/<del>/g, '<s>').replace(/<\/del>/g, '</s>');
function editorMarkdown(quill) {
  const converter = new TurndownService({ headingStyle: 'atx', codeBlockStyle: 'fenced', bulletListMarker: '-', emDelimiter: '*' });
  converter.addRule('strike', { filter: ['del', 's', 'strike'], replacement: content => content ? `~~${content}~~` : '' });
  const document = new DOMParser().parseFromString(quill.getSemanticHTML(), 'text/html');
  // Turndown recognizes pre > code, while Quill exports plain pre elements.
  document.querySelectorAll('pre').forEach(pre => {
    if (pre.querySelector('code')) return;
    const code = document.createElement('code');
    code.textContent = pre.textContent.replace(/^\n/, '').replace(/\n$/, '');
    pre.replaceChildren(code);
  });
  return converter.turndown(clean(document.body.innerHTML));
}
export function editor(root) {
  if (!window.Quill || !window.DOMPurify || !window.marked || !window.TurndownService)
    throw new Error('Editor requires quill.js, purify.js, marked.js and turndown.js');
  const source = root.querySelector('textarea'), host = root.querySelector('[data-ui-editor-host]');
  let state = states.get(root);
  if (state && state.source !== source) { destroy(root); state = null; }
  if (!state) {
    host.replaceChildren();
    const area = document.createElement('div'); host.append(area);
    const quill = new Quill(area, {
      theme: 'snow', readOnly: blocked(source),
      formats: ['header','bold','italic','strike','blockquote','list','link','code-block'],
      modules: { toolbar: [[{ header: [1, 2, 3, false] }], ['bold','italic','strike'], [{ list: 'ordered' }, { list: 'bullet' }], ['blockquote','code-block','link'], ['clean']] },
    });
    const html = markdownHtml(source.value);
    quill.clipboard.dangerouslyPasteHTML(html, 'silent');
    quill.root.setAttribute('role', 'textbox'); quill.root.setAttribute('aria-multiline', 'true');
    quill.root.setAttribute('aria-label', source.labels?.[0]?.textContent || source.getAttribute('aria-label') || 'Rich text content');
    quill.root.id = source.id ? source.id + '-editor' : '';
    if (source.hasAttribute('aria-describedby')) quill.root.setAttribute('aria-describedby', source.getAttribute('aria-describedby'));
    all(host, '.ql-toolbar button').forEach(button => {
      const format = [...button.classList].find(c => c.startsWith('ql-'))?.slice(3) || 'Format';
      button.type = 'button'; button.setAttribute('aria-label', `${format}${button.value ? ' ' + button.value : ''}`);
    });
    source.classList.add('ui-widget-source'); source.tabIndex = -1;
    state = { kind: 'editor', source, host, quill, value: source.value, syncing: false };
    states.set(root, state);
    const change = () => {
      if (state.syncing || blocked(source)) return;
      source.value = quill.getLength() <= 1 ? '' : editorMarkdown(quill);
      state.value = source.value; emit(source);
    };
    quill.on('text-change', change);
    const invalid = () => quill.focus(); source.addEventListener('invalid', invalid);
    state.cleanup = () => { quill.off('text-change', change); source.removeEventListener('invalid', invalid); source.classList.remove('ui-widget-source'); source.removeAttribute('tabindex'); quill.disable(); host.replaceChildren(); };
  }
  state.quill.enable(!blocked(source));
  state.quill.root.setAttribute('aria-readonly', String(blocked(source)));
  state.quill.root.setAttribute('aria-invalid', source.getAttribute('aria-invalid') || 'false');
  all(host, '.ql-toolbar button, .ql-toolbar select').forEach(el => { el.disabled = blocked(source); });
  if (source.value !== state.value) {
    state.syncing = true;
    const range = state.quill.getSelection();
    state.quill.clipboard.dangerouslyPasteHTML(markdownHtml(source.value), 'silent');
    if (range) state.quill.setSelection(Math.min(range.index, state.quill.getLength() - 1), 0, 'silent');
    state.syncing = false; state.value = source.value;
  }
}
