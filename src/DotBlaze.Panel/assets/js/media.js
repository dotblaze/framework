// One delegated listener also handles galleries inserted by Live; no per-card lifecycle state.
if (!window.DotBlazeMedia) {
    window.DotBlazeMedia = true;
    let closeActive;
    const safeUrl = value => {
        if (typeof value !== 'string' || /[\\\x00-\x1f\x7f]/.test(value) || value.startsWith('//')) throw new Error('Invalid media URL.');
        const url = new URL(value, location.origin);
        if (!['http:', 'https:'].includes(url.protocol) || url.username || url.password) throw new Error('Invalid media URL.');
        return url.href;
    };
    const node = (tag, className, text) => {
        const element = document.createElement(tag);
        if (className) element.className = className;
        if (text) element.textContent = text;
        return element;
    };
    const icons = {
        Previous: 'm15 18-6-6 6-6',
        Next: 'm9 6 6 6-6 6',
        'Zoom in': 'm21 21-5.2-5.2 M18 10.5a7.5 7.5 0 1 1-15 0 7.5 7.5 0 0 1 15 0 M7.5 10.5h6 M10.5 7.5v6',
        'Reset zoom': 'm21 21-5.2-5.2 M18 10.5a7.5 7.5 0 1 1-15 0 7.5 7.5 0 0 1 15 0 M7.5 10.5h6',
        'Open file': 'M15 3h6v6 M21 3 10 14 M11 3H5a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h14a2 2 0 0 0 2-2v-6',
        Download: 'M12 3v12 m-5-5 5 5 5-5 M3 16v3a2 2 0 0 0 2 2h14a2 2 0 0 0 2-2v-3',
        Close: 'm6 6 12 12 M6 18 18 6',
    };
    const iconControl = (element, label) => {
        element.setAttribute('aria-label', label); element.title = label;
        // Paths and labels are local constants, never attachment metadata.
        element.innerHTML = `<svg class="fi-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" focusable="false"><path d="${icons[label]}"/></svg>`;
        return element;
    };
    async function readFile(url, limit, types, signal) {
        const response = await fetch(url, { signal, credentials: 'same-origin', referrerPolicy: 'no-referrer' });
        if (!response.ok || !types.includes(response.headers.get('content-type')?.split(';')[0].trim().toLowerCase())) {
            await response.body?.cancel(); throw new Error('Preview unavailable.');
        }
        if (Number(response.headers.get('content-length')) > limit || !response.body) {
            await response.body?.cancel(); throw new Error('File too large to preview.');
        }
        const reader = response.body.getReader(), chunks = [];
        let size = 0;
        try {
            while (true) {
                const { value, done } = await reader.read();
                if (done) break;
                size += value.length;
                if (size > limit) throw new Error('File too large to preview.');
                chunks.push(value);
            }
        } finally { await reader.cancel(); reader.releaseLock(); }
        return new Blob(chunks);
    }
    document.addEventListener('click', event => {
        const trigger = event.target.closest?.('[data-media-item]');
        const gallery = trigger?.closest('[data-db-media]');
        if (!gallery || event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
        let items;
        try {
            items = [...gallery.querySelectorAll('[data-media-item]')].map(link => {
                const item = JSON.parse(link.dataset.mediaItem);
                return { ...item, url: safeUrl(item.url), link };
            });
        } catch { event.preventDefault(); return; }
        event.preventDefault(); closeActive?.();
        let index = items.findIndex(item => item.link === trigger), controller, objectUrl, image, zoom = 1, drag;
        const dialog = node('dialog', 'db-media-dialog');
        dialog.setAttribute('live:ignore', '');
        dialog.setAttribute('aria-label', 'Media viewer');
        const header = node('header', 'db-media-toolbar');
        const title = node('h2', 'db-media-title');
        const count = node('span', 'db-media-meta'); count.setAttribute('aria-live', 'polite');
        const button = (text, action) => {
            const button = iconControl(node('button', 'fi-btn'), text); button.type = 'button'; button.addEventListener('click', action); return button;
        };
        const previous = button('Previous', () => show(index - 1));
        const next = button('Next', () => show(index + 1));
        const zoomButton = button('Zoom in', () => {
            if (!image) return;
            zoom = zoom === 1 ? 2 : 1;
            if (zoom === 2) {
                const rect = image.getBoundingClientRect();
                image.style.width = `${rect.width * 2}px`; image.style.height = `${rect.height * 2}px`;
            } else { image.style.width = ''; image.style.height = ''; }
            body.classList.toggle('is-zoomed', zoom === 2);
            iconControl(zoomButton, zoom === 2 ? 'Reset zoom' : 'Zoom in');
            zoomButton.setAttribute('aria-pressed', String(zoom === 2));
        });
        const open = iconControl(node('a', 'fi-btn'), 'Open file'); open.target = '_blank'; open.rel = 'noopener noreferrer';
        const download = iconControl(node('a', 'fi-btn'), 'Download'); download.setAttribute('download', ''); download.target = '_blank'; download.rel = 'noopener noreferrer';
        const close = button('Close', () => dialog.close()); close.autofocus = true;
        header.append(title, count, previous, next, zoomButton, open, download, close);
        const body = node('div', 'db-media-body'); body.tabIndex = 0; body.setAttribute('aria-label', 'File preview');
        const caption = node('p', 'db-media-caption');
        const status = node('p', 'db-media-status'); status.setAttribute('role', 'status');
        dialog.append(header, body, caption, status);
        gallery.append(dialog);
        const cleanup = () => {
            controller?.abort();
            for (const player of body.querySelectorAll('video,audio')) { player.pause(); player.removeAttribute('src'); player.load(); }
            body.replaceChildren();
            if (objectUrl) { URL.revokeObjectURL(objectUrl); objectUrl = null; }
            image = null; zoom = 1; drag = null;
            body.classList.remove('is-zoomed');
        };
        const observer = new MutationObserver(() => {
            if (!gallery.isConnected || !trigger.isConnected || !dialog.isConnected) dispose();
        });
        let disposed = false;
        function dispose() {
            if (disposed) return;
            disposed = true; observer.disconnect(); cleanup(); dialog.remove(); closeActive = null;
            if (trigger.isConnected) trigger.focus();
        }
        async function show(position) {
            index = Math.max(0, Math.min(position, items.length - 1));
            cleanup(); controller = new AbortController();
            const signal = controller.signal, item = items[index];
            title.textContent = item.name || 'File'; count.textContent = `${index + 1} / ${items.length}`;
            dialog.setAttribute('aria-label', `Media viewer: ${item.name || 'File'}`);
            caption.textContent = item.caption || ''; status.textContent = '';
            previous.disabled = index === 0; next.disabled = index === items.length - 1;
            zoomButton.hidden = item.kind !== 'image'; iconControl(zoomButton, 'Zoom in'); zoomButton.setAttribute('aria-pressed', 'false');
            open.href = download.href = item.url;
            body.scrollTop = body.scrollLeft = 0;
            const failed = () => { if (!signal.aborted) status.textContent = 'Preview unavailable. Use Open file or Download.'; };
            if (item.kind === 'image') {
                image = node('img'); image.alt = item.name || 'Image'; image.draggable = false; image.referrerPolicy = 'no-referrer';
                image.addEventListener('error', failed); image.src = item.url; body.append(image);
            } else if (['video', 'audio'].includes(item.kind)) {
                const player = node(item.kind); player.controls = true; player.preload = 'metadata';
                player.setAttribute('aria-label', item.name || item.kind);
                if (item.kind === 'video') player.playsInline = true;
                player.addEventListener('error', failed); player.src = item.url; body.append(player);
            } else if (item.kind === 'text' || item.kind === 'pdf') {
                status.textContent = 'Loading preview…';
                try {
                    const pdf = item.kind === 'pdf';
                    const file = await readFile(item.url, pdf ? 20 * 1024 * 1024 : 256 * 1024,
                        pdf ? ['application/pdf'] : ['text/plain', 'text/csv', 'application/json'], signal);
                    if (signal.aborted) return;
                    if (pdf) {
                        // Only a bounded PDF response is embedded, never an arbitrary URL/HTML document.
                        if (!(await file.slice(0, 5).text()).startsWith('%PDF-')) throw new Error('Invalid PDF.');
                        if (signal.aborted) return;
                        objectUrl = URL.createObjectURL(new Blob([file], { type: 'application/pdf' }));
                        // A sandboxed frame blocks native PDF viewers. Embed only the validated,
                        // explicitly PDF-typed blob above, never the original URL or an HTML response.
                        const frame = node('iframe'); frame.title = item.name || 'PDF preview'; frame.src = objectUrl;
                        body.append(frame); status.textContent = 'PDF not displayed? Use Open file or Download.';
                    } else {
                        const text = await file.text();
                        if (signal.aborted) return;
                        body.append(node('pre', '', text)); status.textContent = '';
                    }
                } catch { failed(); }
            } else status.textContent = 'No preview for this file type. Use Open file or Download.';
        }
        body.addEventListener('pointerdown', event => {
            if (zoom !== 2 || event.button !== 0) return;
            drag = { x: event.clientX, y: event.clientY, left: body.scrollLeft, top: body.scrollTop };
            body.setPointerCapture(event.pointerId); event.preventDefault();
        });
        body.addEventListener('pointermove', event => {
            if (drag) { body.scrollLeft = drag.left + drag.x - event.clientX; body.scrollTop = drag.top + drag.y - event.clientY; }
        });
        body.addEventListener('pointerup', () => { drag = null; });
        body.addEventListener('pointercancel', () => { drag = null; });
        dialog.addEventListener('keydown', event => {
            if (zoom !== 1 || ['VIDEO', 'AUDIO', 'IFRAME'].includes(event.target.tagName)) return;
            if (event.key === 'ArrowLeft' || event.key === 'ArrowRight') {
                event.preventDefault(); show(index + (event.key === 'ArrowLeft' ? -1 : 1));
            }
        });
        dialog.addEventListener('close', dispose);
        observer.observe(document.body, { childList: true, subtree: true });
        closeActive = () => { dialog.close(); dispose(); };
        dialog.showModal(); show(index);
    });
}
