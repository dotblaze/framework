(() => {
  const byId = id => document.getElementById(id);
  const text = id => byId(id).textContent;
  const theme = byId('theme');
  const themeKey = 'dotblaze.exception.theme';
  try {
    const saved = localStorage.getItem(themeKey);
    if (saved === 'dark' || saved === 'light') theme.value = saved;
  } catch { /* Storage may be disabled. */ }
  document.documentElement.dataset.theme = theme.value;
  theme.addEventListener('change', () => {
    document.documentElement.dataset.theme = theme.value;
    try { localStorage.setItem(themeKey, theme.value); } catch { /* Apply for this page. */ }
  });

  const frames = [...document.querySelectorAll('.frame')];
  const initial = frames.find(frame => frame.getAttribute('aria-pressed') === 'true');
  function selectFrame(selected) {
    for (const frame of frames) {
      const active = frame === selected;
      frame.setAttribute('aria-pressed', String(active));
      byId(frame.getAttribute('aria-controls')).hidden = !active;
    }
  }
  for (const frame of frames) frame.addEventListener('click', () => selectFrame(frame));
  const libraries = byId('libraries');
  libraries?.addEventListener('click', () => {
    const show = libraries.getAttribute('aria-expanded') === 'false';
    for (const frame of frames.filter(f => f.dataset.library === 'true')) {
      if (!show && frame.getAttribute('aria-pressed') === 'true') selectFrame(initial);
      frame.hidden = !show;
    }
    libraries.setAttribute('aria-expanded', String(show));
    libraries.textContent = show ? 'Hide library frames' : 'Show library frames';
  });

  // Color only text nodes. Source excerpts can contain arbitrary markup.
  const tokens = /(\/\/.*)|("(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*')|\b(await|async|public|private|internal|protected|return|throw|new|var|if|else|class|static|void|using|null|true|false|try|catch|string|int|namespace|yield)\b/g;
  for (const code of document.querySelectorAll('.code-line code')) {
    const line = code.textContent;
    const parts = document.createDocumentFragment();
    let end = 0;
    for (const match of line.matchAll(tokens)) {
      parts.append(line.slice(end, match.index));
      const token = document.createElement('span');
      token.className = match[1] ? 'comment' : match[2] ? 'string' : 'keyword';
      token.textContent = match[0];
      parts.append(token);
      end = match.index + match[0].length;
    }
    if (end) {
      parts.append(line.slice(end));
      code.replaceChildren(parts);
    }
  }

  function fenced(value) {
    const ticks = String.fromCharCode(96);
    let longest = 2;
    for (const match of value.matchAll(/\x60+/g)) longest = Math.max(longest, match[0].length);
    const fence = ticks.repeat(longest + 1);
    return [fence, value, fence].join('\n');
  }
  function markdown() {
    const sections = ['# ' + text('exception-type'), text('message'),
      document.querySelector('.status').textContent.trim(), text('method') + ' ' + text('address'), text('versions')];
    const source = document.querySelector('.source:not([hidden])');
    if (source?.querySelector('.code-lines')) {
      const lines = [...source.querySelectorAll('.code-line')].map(line =>
        line.querySelector('.line-number').textContent + '  ' + line.querySelector('code').textContent);
      sections.push('## ' + source.querySelector('.source-heading').textContent, fenced(lines.join('\n')));
    }
    for (const card of document.querySelectorAll('.details-grid .card')) {
      const rows = [...card.querySelectorAll('dt')].map(dt => dt.textContent + ': ' + dt.nextElementSibling.textContent);
      if (rows.length) sections.push('## ' + card.querySelector('h3').textContent, fenced(rows.join('\n')));
    }
    sections.push('## Exception trace', fenced(text('raw-trace')));
    return sections.join('\n\n');
  }

  let noticeTimer;
  byId('copy').addEventListener('click', async () => {
    const report = markdown();
    const notice = byId('notice');
    try {
      await navigator.clipboard.writeText(report);
      notice.textContent = 'Markdown copied';
    } catch {
      // Also works on plain HTTP and when clipboard permission is unavailable.
      const dialog = document.createElement('dialog');
      const area = document.createElement('textarea');
      area.setAttribute('aria-label', 'Markdown report');
      area.readOnly = true;
      area.value = report;
      const close = document.createElement('button');
      close.textContent = 'Close';
      close.addEventListener('click', () => dialog.close());
      const title = document.createElement('h3');
      title.textContent = 'Copy Markdown report';
      dialog.setAttribute('aria-label', title.textContent);
      dialog.append(title, area, close);
      dialog.addEventListener('close', () => { dialog.remove(); byId('copy').focus(); });
      document.body.append(dialog);
      dialog.showModal();
      area.select();
    }
    clearTimeout(noticeTimer);
    noticeTimer = setTimeout(() => { notice.textContent = ''; }, 2400);
  });
})();
