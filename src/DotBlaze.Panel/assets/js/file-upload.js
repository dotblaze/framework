import * as FilePond from '../../../DotBlaze.UI/node_modules/filepond/dist/filepond.esm.js';
import ValidateType from '../../../DotBlaze.UI/node_modules/filepond-plugin-file-validate-type/dist/filepond-plugin-file-validate-type.esm.js';
import ValidateSize from '../../../DotBlaze.UI/node_modules/filepond-plugin-file-validate-size/dist/filepond-plugin-file-validate-size.esm.js';
import Preview from '../../../DotBlaze.UI/node_modules/filepond-plugin-image-preview/dist/filepond-plugin-image-preview.esm.js';
import Exif from '../../../DotBlaze.UI/node_modules/filepond-plugin-image-exif-orientation/dist/filepond-plugin-image-exif-orientation.esm.js';
import Crop from '../../../DotBlaze.UI/node_modules/filepond-plugin-image-crop/dist/filepond-plugin-image-crop.esm.js';
import Resize from '../../../DotBlaze.UI/node_modules/filepond-plugin-image-resize/dist/filepond-plugin-image-resize.esm.js';
import Transform from '../../../DotBlaze.UI/node_modules/filepond-plugin-image-transform/dist/filepond-plugin-image-transform.esm.js';
import Cropper from '../../../DotBlaze.UI/node_modules/cropperjs/dist/cropper.esm.js';

FilePond.registerPlugin(ValidateType, ValidateSize, Exif, Preview, Crop, Resize, Transform);
const ratio = value => value ? value.split(':').reduce((a, b) => +a / +b) : NaN;

function editImage(file, options, parent) {
    return new Promise((resolve, reject) => {
        const dialog = document.createElement('dialog');
        dialog.className = 'fi-image-editor' + (options.circle ? ' fi-circle-cropper' : '');
        dialog.setAttribute('aria-label', 'Edit image');
        const title = document.createElement('h2'); title.textContent = 'Edit image';
        const viewport = document.createElement('div'); viewport.className = 'fi-image-editor-viewport';
        const image = document.createElement('img'); image.alt = 'Image to crop';
        const url = URL.createObjectURL(file); image.src = url;
        viewport.append(image);
        const controls = document.createElement('div'); controls.className = 'fi-image-editor-controls';
        const status = document.createElement('p'); status.setAttribute('role', 'alert');
        dialog.append(title, viewport, controls, status); parent.append(dialog);
        let cropper, finished = false;
        const finish = value => { if (finished) return; finished = true; cropper?.destroy(); URL.revokeObjectURL(url); dialog.close(); dialog.remove(); resolve(value); };
        const button = (label, action) => { const b = document.createElement('button'); b.type = 'button'; b.textContent = label; b.addEventListener('click', action); controls.append(b); return b; };
        button('Rotate left', () => cropper.rotate(-90)); button('Rotate right', () => cropper.rotate(90));
        button('Flip horizontal', () => cropper.scaleX(-cropper.getData().scaleX));
        button('Flip vertical', () => cropper.scaleY(-cropper.getData().scaleY));
        button('Zoom in', () => cropper.zoom(0.1)); button('Zoom out', () => cropper.zoom(-0.1));
        button('Reset', () => cropper.reset());
        const select = document.createElement('select'); select.setAttribute('aria-label', 'Crop aspect ratio');
        for (const value of options.circle ? ['1:1'] : options.editorRatios) { const o = document.createElement('option'); o.value = value || ''; o.textContent = value || 'Free crop'; select.append(o); }
        select.addEventListener('change', () => cropper.setAspectRatio(ratio(select.value))); controls.append(select);
        button('Cancel', () => finish(null));
        const save = button('Apply', () => {
            save.disabled = true;
            try {
                const canvas = cropper.getCroppedCanvas({ width: options.editorWidth || undefined, height: options.editorHeight || undefined, maxWidth: 16384, maxHeight: 16384, fillColor: options.imageTransformCanvasBackgroundColor || undefined });
                if (!canvas) throw new Error('The image could not be cropped.');
                if (options.circle) {
                    const context = canvas.getContext('2d'); context.globalCompositeOperation = 'destination-in';
                    context.beginPath(); context.ellipse(canvas.width / 2, canvas.height / 2, canvas.width / 2, canvas.height / 2, 0, 0, Math.PI * 2); context.fill();
                }
                const type = options.circle ? 'image/png' : ['image/jpeg', 'image/webp'].includes(file.type) ? file.type : 'image/png';
                canvas.toBlob(blob => {
                    if (!blob) { status.textContent = 'The image could not be encoded.'; save.disabled = false; return; }
                    const extension = type === 'image/jpeg' ? 'jpg' : type.split('/')[1];
                    finish(new File([blob], file.name.replace(/\.[^.]+$/, '') + '.' + extension, { type }));
                }, type, 0.92);
            } catch (e) { status.textContent = e.message; save.disabled = false; }
        });
        dialog.addEventListener('cancel', e => { e.preventDefault(); finish(null); });
        image.onerror = () => { finish(null); reject(new Error('Cannot decode this image.')); };
        dialog.showModal();
        cropper = new Cropper(image, { viewMode: options.editorMode, aspectRatio: options.circle ? 1 : ratio(select.value), autoCropArea: 1, checkOrientation: options.allowImageExifOrientation });
    });
}

export function fileUpload(root) {
    const input = root.querySelector('[data-fi-file-input]'), host = root.querySelector('[data-fi-pond-host]');
    const options = JSON.parse(root.dataset.options), state = () => root.querySelector('[data-fi-state]');
    const component = () => window.Live?.find(root.closest('[live\\:id]')?.getAttribute('live:id'));
    const actions = host.querySelector('.fi-upload-actions'), error = host.querySelector('.fi-upload-error');
    let stored = JSON.parse(root.dataset.files), syncing = true, signature = root.dataset.files;
    const requests = new Set();
    const tokens = new Map();
    let editing = false;
    const existing = () => stored.map(file => ({ source: file.path, options: { type: 'local', metadata: { stored: file.path }, ...(!file.url || !options.allowImagePreview ? { file: { name: file.name, size: 0, type: 'application/octet-stream' } } : {}) } }));
    const write = () => {
        if (syncing) return;
        const items = pond.getFiles();
        const paths = items.map(item => item.getMetadata('stored')).filter(Boolean);
        const pending = items.map(item => tokens.get(item.id)).filter(Boolean);
        const value = options.allowMultiple ? JSON.stringify(paths) : paths[0] || '';
        state().value = value;
        const live = component();
        if (live) {
            live.set(root.dataset.statePath, value);
            live.set(root.dataset.uploadPath, options.allowMultiple ? pending : pending[0] || null);
        }
    };
    const renderActions = () => {
        actions.replaceChildren();
        for (const item of pond.getFiles()) {
            const file = stored.find(f => f.path === item.getMetadata('stored'));
            for (const [label, url] of [['Open', file?.open], ['Download', file?.download]]) if (url) {
                const link = document.createElement('a'); link.href = url; link.textContent = `${label} ${file.name}`;
                if (label === 'Open') { link.target = '_blank'; link.rel = 'noopener noreferrer'; } else link.download = file.name;
                actions.append(link);
            }
            if (options.editor && !options.disabled && item.file instanceof Blob && /^image\//.test(item.file.type)) {
                const button = document.createElement('button'); button.type = 'button'; button.textContent = `Edit ${item.filename}`;
                button.addEventListener('click', async () => {
                    if (editing) return;
                    editing = true; button.disabled = true;
                    try {
                        const edited = await editImage(item.file, options, host);
                        if (edited) {
                            // Keep the original until the replacement has passed validation and upload.
                            const index = pond.getFiles().findIndex(f => f.id === item.id);
                            const oldMax = pond.maxFiles; pond.maxFiles = oldMax + 1;
                            const oldMultiple = pond.allowMultiple; pond.allowMultiple = true;
                            const oldInstant = pond.instantUpload; pond.instantUpload = false;
                            try {
                                const replacement = await pond.addFile(edited, { index });
                                try { if (component()) await pond.processFile(replacement.id); }
                                catch (e) { await pond.removeFile(replacement.id); throw e; }
                                await pond.removeFile(item.id); write();
                            } finally { pond.maxFiles = oldMax; pond.allowMultiple = oldMultiple; pond.instantUpload = oldInstant; }
                        }
                    } catch (e) { error.textContent = e.message || 'Image editing failed.'; }
                    finally { editing = false; button.disabled = false; }
                });
                actions.append(button);
            }
        }
    };
    const previewHeight = parseFloat(options.imagePreviewHeight);
    options.imagePreviewHeight = options.imagePreviewHeight.endsWith('rem') ? previewHeight * parseFloat(getComputedStyle(document.documentElement).fontSize) : options.imagePreviewHeight.endsWith('em') ? previewHeight * parseFloat(getComputedStyle(root).fontSize) : previewHeight;
    const pond = FilePond.create(input, {
        ...options, credits: false, name: input.name, labelIdle: 'Drag & Drop your files or <span class="filepond--label-action">Browse</span>',
        allowImageCrop: !!options.imageCropAspectRatio, storeAsFile: !component(), instantUpload: !!component(),
        fileValidateTypeDetectType: (file, type) => Promise.resolve(options.mimeTypeMap[file.name.split('.').pop().toLowerCase()] || type),
        server: component() ? {
            load: (path, load, fail, progress, abort) => {
                const file = stored.find(f => f.path === path), controller = new AbortController();
                if (!file?.url) { fail('Preview unavailable'); return; }
                fetch(file.url, { signal: controller.signal }).then(r => { if (!r.ok) throw new Error('Cannot load preview'); return r.blob(); }).then(blob => load(new File([blob], file.name, { type: blob.type }))).catch(e => { if (e.name !== 'AbortError') fail(e.message); });
                return { abort() { controller.abort(); abort(); } };
            },
            process: (name, file, metadata, load, fail, progress, abort) => {
                const live = component(), xhr = new XMLHttpRequest();
                const body = new FormData(); body.append('files', file, file.name); body.append('snapshot', live.snapshot); body.append('checksum', live.checksum);
                const done = live.loading(true, [root.dataset.uploadPath]);
                let ended = false;
                const finish = () => { if (ended) return; ended = true; requests.delete(xhr); done(); };
                requests.add(xhr);
                xhr.open('POST', '/_live/upload');
                xhr.setRequestHeader('RequestVerificationToken', document.querySelector('meta[name="live-token"]')?.content || '');
                xhr.setRequestHeader('Accept', 'application/json');
                xhr.upload.onprogress = e => progress(e.lengthComputable, e.loaded, e.total);
                xhr.onload = () => {
                    try {
                        const json = JSON.parse(xhr.responseText);
                        if (xhr.status < 200 || xhr.status >= 300 || !json.tokens?.[0]) throw new Error(json.message || 'Upload failed.');
                        load(json.tokens[0]);
                    } catch (e) { fail(e.message); } finally { finish(); }
                };
                xhr.onerror = () => { finish(); fail('Upload failed. Check your connection.'); };
                xhr.onabort = finish;
                xhr.send(body);
                return { abort() { xhr.abort(); abort(); } };
            },
            revert: (token, load) => { for (const [id, value] of tokens) if (value === token) tokens.delete(id); write(); load(); },
        } : null,
        files: existing(),
        oninit: () => { host.querySelector('.fi-upload-placeholder')?.remove(); },
        onprocessfile: (failure, item) => { if (!failure) { tokens.set(item.id, item.serverId); write(); } renderActions(); },
        onaddfile: () => renderActions(),
        onremovefile: (failure, item) => { if (!failure) { tokens.delete(item.id); write(); renderActions(); } },
        onreorderfiles: write,
        onerror: problem => { error.textContent = problem.main || 'Upload failed.'; },
    });
    syncing = false;
    const form = root.closest('form');
    const guard = event => {
        if (editing || pond.getFiles().some(item => !item.getMetadata('stored') && (component() ? item.status !== FilePond.FileStatus.PROCESSING_COMPLETE : item.status !== FilePond.FileStatus.IDLE))) {
            event.preventDefault(); event.stopImmediatePropagation(); error.textContent = 'Wait for uploads to finish or remove failed files.';
        }
    };
    form?.addEventListener('submit', guard, true);
    return {
        sync() {
            if (signature === root.dataset.files) return;
            signature = root.dataset.files; stored = JSON.parse(signature);
            // A successful save/fill changes stored paths and clears the server's pending uploads.
            if (!component()?.get(root.dataset.uploadPath)?.length) {
                syncing = true; tokens.clear();
                pond.removeFiles().then(() => pond.addFiles(existing())).finally(() => { syncing = false; renderActions(); });
            }
        },
        destroy() {
            for (const xhr of requests) xhr.abort();
            form?.removeEventListener('submit', guard, true);
            // A Live morph can detach the pond before the field is destroyed; FilePond then restores the original
            // input next to its root element, which needs a parent.
            if (!pond.element.parentNode) document.createElement('div').append(pond.element);
            pond.destroy();
        },
    };
}
