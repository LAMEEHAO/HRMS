(() => {
    const canPreview = {
        image: new Set(['image/png', 'image/jpeg', 'image/gif', 'image/webp', 'image/avif']),
        pdf: new Set(['application/pdf']),
        audio: new Set(['audio/mp4', 'audio/mpeg', 'audio/wav', 'audio/flac', 'audio/ogg']),
        video: new Set(['video/mp4', 'video/webm']),
        text: new Set(['text/plain', 'text/csv'])
    };
    const safeUrl = value => {
        const url = new URL(value, location.href);
        if (url.origin !== location.origin) throw new Error('Invalid attachment address');
        return url;
    };
    const readJson = async response => {
        const data = await response.json().catch(() => null);
        if (!response.ok || !data || response.redirected)
            throw Object.assign(new Error(data?.message || ''), { code: data?.code });
        return data;
    };

    function initialize(root) {
        root.dataset.initialized = 'true';
        const find = selector => root.querySelector(selector);
        const message = key => root.dataset['msg' + key];
        const saved = find('[data-task-file-saved]');
        const loading = find('[data-task-file-loading]');
        const listError = find('[data-task-file-list-error]');
        const alert = find('[data-task-file-error]');
        const status = find('[data-task-file-status]');
        const rowTemplate = find('[data-task-file-row-template]');
        const picker = find('[data-task-file-picker]');
        const input = find('[data-task-file-input]');
        const browse = find('[data-task-file-browse]');
        const queued = find('[data-task-file-queue]');
        const controls = find('[data-task-file-controls]');
        const send = find('[data-task-file-upload]');
        const retry = find('[data-task-file-retry]');
        const cancel = find('[data-task-file-cancel]');
        const dialog = find('[data-task-file-preview]');
        const result = find('[data-task-file-preview-content]');
        const previewLoading = find('[data-task-file-preview-loading]');
        const previewError = find('[data-task-file-preview-error]');
        const number = new Intl.NumberFormat(undefined, { maximumFractionDigits: 1 });
        const date = new Intl.DateTimeFormat(undefined, { day: 'numeric', month: 'short' });
        const expiryText = message('Unavailable');
        const headers = { [root.dataset.tokenHeader || 'RequestVerificationToken']: root.dataset.token };
        const replace = root.dataset.replace === 'true';
        const kind = root.dataset.kind;
        let current, pending = [], uploadId, xhr, queueState, uploadProgress, requestNumber = 0;
        let previewRequest, previewUrl, previewId;

        const setError = (target, text) => {
            if (!target) return;
            target.textContent = text;
            target.hidden = !text;
        };
        const size = bytes => bytes >= 1_000_000
            ? number.format(bytes / 1_000_000) + ' MB'
            : bytes >= 1_000 ? number.format(bytes / 1_000) + ' KB' : number.format(bytes) + ' B';
        const extension = name => name.includes('.') ? name.split('.').at(-1).toUpperCase().slice(0, 12) : 'FILE';
        const downloadFile = file => {
            const link = document.createElement('a');
            link.href = safeUrl(file.downloadUrl).href;
            link.download = file.name;
            link.click();
        };

        function makeRow(file, details) {
            const row = rowTemplate.content.firstElementChild.cloneNode(true);
            const end = file.name.lastIndexOf('.');
            const suffixStart = end > 0 && file.name.length - end <= 12 ? end : Math.max(file.name.length - 9, 0);
            const split = file.name.length > 12 ? suffixStart : file.name.length;
            row.querySelector('[data-task-file-stem]').textContent = file.name.slice(0, split);
            row.querySelector('[data-task-file-tail]').textContent = file.name.slice(split);
            row.querySelector('.task-file-name').title = file.name;
            row.querySelector('[data-task-file-meta]').textContent = details.join(' · ');
            row.dataset.fileCategory = file.category || 'other';
            return row;
        }

        function attachAction(row, action, handler) {
            const button = row.querySelector('[data-task-file-action="' + action + '"]');
            button.hidden = false;
            button.addEventListener('click', handler);
        }

        const fetchList = async () => {
            const url = safeUrl(root.dataset.listUrl);
            url.searchParams.set('taskId', root.dataset.taskId);
            url.searchParams.set('history', root.dataset.history);
            return readJson(await fetch(url, { cache: 'no-store', redirect: 'error' }));
        };

        function showList(data) {
            current = data;
            if (picker) {
                picker.hidden = !(kind === 'material' ? data.canUploadMaterials : data.canUploadSubmission);
                renderQueue();
            }
            const shown = data.files.filter(file => file.kind === kind);
            loading.hidden = shown.length !== 0;
            loading.textContent = message('Empty');
            saved.replaceChildren(...shown.map(file => {
                const details = [file.mimeType === 'application/pdf' ? 'PDF' : extension(file.name),
                    size(file.sizeBytes), file.uploadedByName, date.format(new Date(file.createdAt))].filter(Boolean);
                if (file.historical) details.push(message('History').replace('{0}', file.version));
                if (file.status === 'pending') details.push(message('Scanning'));
                if (file.status === 'blocked') details.push(message('Blocked'));
                if (file.status === 'failed') details.push(expiryText);
                const row = makeRow(file, details);
                if (file.downloadUrl) attachAction(row, 'download', () => withFreshFile(file.id, downloadFile));
                if (file.preview && canPreview[file.preview]?.has(file.mimeType))
                    attachAction(row, 'preview', () => openPreview(file));
                if (file.canRemove) attachAction(row, 'remove', async () => {
                    if (!window.confirm(message('Remove'))) return;
                    try {
                        const data = new FormData();
                        data.set('taskId', root.dataset.taskId);
                        data.set('fileId', file.id);
                        const response = await fetch(safeUrl(root.dataset.removeUrl),
                            { method: 'POST', body: data, headers, redirect: 'error' });
                        if (!response.ok) await readJson(response);
                        await reloadList();
                    } catch (error) { setError(listError, error.message || message('Failed')); }
                });
                return row;
            }));
        }

        async function reloadList() {
            const version = ++requestNumber;
            setError(listError, '');
            try {
                const data = await fetchList();
                if (version === requestNumber) showList(data);
            } catch (error) {
                if (version !== requestNumber) return;
                loading.hidden = true;
                setError(listError, error.message || message('Failed'));
            }
        }

        async function withFreshFile(id, action) {
            try {
                const data = await fetchList();
                const file = data.files.find(item => item.id === id && item.downloadUrl);
                if (!file) throw new Error(expiryText);
                return await action(file);
            } catch (error) { setError(listError, error.message || message('Failed')); }
        }

        function renderQueue() {
            if (!picker) return;
            controls.hidden = !pending.length || picker.hidden;
            send.hidden = !!xhr || queueState === 'failed' || queueState === 'blocked';
            retry.hidden = !!xhr || queueState !== 'failed';
            cancel.hidden = !xhr;
            browse.disabled = !!xhr;
            queued.replaceChildren(...pending.map((file, index) => {
                const label = queueState === 'uploading' ? message('Uploading')
                    : queueState === 'scanning' ? message('Scanning')
                        : queueState === 'blocked' ? message('Blocked')
                            : queueState === 'failed' ? expiryText : null;
                const row = makeRow(file, [extension(file.name), size(file.size), label].filter(Boolean));
                if (xhr && queueState === 'uploading') {
                    const progress = row.querySelector('[data-task-file-progress]');
                    progress.hidden = false;
                    if (uploadProgress != null) progress.value = uploadProgress;
                }
                if (!xhr) attachAction(row, 'clear', () => {
                    pending.splice(index, 1);
                    uploadId = null;
                    queueState = null;
                    setError(alert, '');
                    renderQueue();
                });
                return row;
            }));
        }

        function collect(files) {
            if (xhr || !current || picker.hidden || !files.length) return;
            const combined = [...pending, ...files];
            const limits = current.limits;
            const replaced = replace ? current.files.filter(file => file.kind === 'submission' && !file.historical).length : 0;
            if (combined.length + current.activeCount - replaced > limits.maxFiles
                || combined.some(file => file.size <= 0 || file.size > limits.maxFileBytes)
                || combined.reduce((total, file) => total + file.size, 0) > limits.maxBatchBytes) {
                setError(alert, message('Limits'));
                return;
            }
            pending = combined;
            uploadId = null;
            queueState = null;
            setError(alert, '');
            renderQueue();
        }

        function upload() {
            if (xhr || !pending.length || !current || picker.hidden) return;
            const data = new FormData();
            data.set('taskId', root.dataset.taskId);
            data.set('kind', kind);
            if (!uploadId) uploadId = crypto.randomUUID();
            data.set('uploadId', uploadId);
            if (replace) data.set('expectedVersion', String(current.submissionVersion));
            for (const file of pending) data.append('attachments', file);
            const request = new XMLHttpRequest();
            xhr = request;
            queueState = 'uploading';
            uploadProgress = null;
            status.textContent = message('Uploading');
            setError(alert, '');
            renderQueue();

            request.upload.addEventListener('progress', event => {
                if (!event.lengthComputable) return;
                const percent = Math.round(event.loaded / event.total * 100);
                if (Number.isFinite(percent)) {
                    uploadProgress = percent;
                    queued.querySelectorAll('progress').forEach(bar => { bar.value = percent; });
                    if (percent % 10 === 0) status.textContent = message('Uploading') + ' ' + percent + '%';
                }
            });
            request.upload.addEventListener('load', () => {
                queueState = 'scanning';
                status.textContent = message('Scanning');
                renderQueue();
            });
            const fail = data => {
                xhr = null;
                queueState = data?.code === 'blocked' ? 'blocked' : 'failed';
                setError(alert, data?.message || message('Failed'));
                status.textContent = data?.message || message('Failed');
                renderQueue();
            };
            request.addEventListener('load', () => {
                const response = request.response;
                if (request.status < 200 || request.status >= 300 || !Array.isArray(response?.files)) {
                    fail(response);
                    if (response?.code === 'conflict') void reloadList();
                    return;
                }
                xhr = null;
                pending = [];
                uploadId = null;
                queueState = null;
                status.textContent = message('Complete');
                ++requestNumber;
                showList(response);
                root.dispatchEvent(new CustomEvent('hrms:task-files-changed', { bubbles: true }));
            });
            request.addEventListener('abort', () => {
                xhr = null;
                queueState = null;
                status.textContent = message('Cancelled');
                renderQueue();
                if (root.isConnected) void reloadList();
            });
            request.addEventListener('error', () => fail(null));
            request.addEventListener('timeout', () => fail(null));
            request.open('POST', safeUrl(root.dataset.uploadUrl));
            request.responseType = 'json';
            request.timeout = 180000;
            for (const [key, value] of Object.entries(headers)) request.setRequestHeader(key, value);
            request.send(data);
        }

        if (picker) {
            browse.addEventListener('click', () => input.click());
            input.addEventListener('change', () => {
                collect(input.files);
                input.value = '';
            });
            browse.addEventListener('dragover', event => {
                if (!event.dataTransfer?.types.includes('Files')) return;
                event.preventDefault();
                browse.toggleAttribute('data-dragging', !xhr);
            });
            browse.addEventListener('dragleave', () => browse.removeAttribute('data-dragging'));
            browse.addEventListener('drop', event => {
                if (!event.dataTransfer?.files.length) return;
                event.preventDefault();
                browse.removeAttribute('data-dragging');
                collect(event.dataTransfer.files);
            });
            send.addEventListener('click', upload);
            retry.addEventListener('click', upload);
            cancel.addEventListener('click', () => xhr?.abort());
        }

        async function openPreview(file) {
            previewId = file.id;
            const operation = new AbortController();
            previewRequest = operation;
            result.replaceChildren();
            previewError.hidden = true;
            previewLoading.hidden = false;
            find('[data-task-preview-name]').textContent = file.name;
            dialog.showModal();
            try {
                const data = await fetchList();
                const latest = data.files.find(item => item.id === file.id && item.downloadUrl);
                if (!latest || !canPreview[latest.preview]?.has(latest.mimeType)) throw new Error();
                const response = await fetch(safeUrl(latest.downloadUrl), { signal: operation.signal, redirect: 'error' });
                if (!response.ok) throw new Error();
                const blob = await response.blob();
                if (operation.signal.aborted) return;
                if (latest.preview === 'text') {
                    const content = document.createElement('pre');
                    content.textContent = await blob.slice(0, 128_000).text();
                    if (operation.signal.aborted) return;
                    if (blob.size > 128_000) content.textContent += '\n\n' + message('Truncated');
                    result.append(content);
                    return;
                }
                previewUrl = URL.createObjectURL(blob.slice(0, blob.size, latest.mimeType));
                if (latest.preview === 'pdf') {
                    const viewer = document.createElement('object');
                    viewer.type = 'application/pdf';
                    viewer.data = previewUrl;
                    viewer.setAttribute('aria-label', latest.name);
                    viewer.textContent = previewError.textContent;
                    result.append(viewer);
                } else {
                    const player = document.createElement(latest.preview === 'image' ? 'img' : latest.preview);
                    if (latest.preview === 'image') player.alt = latest.name;
                    else {
                        player.controls = true;
                        player.setAttribute('aria-label', latest.name);
                    }
                    player.addEventListener('error', () => { result.replaceChildren(); previewError.hidden = false; });
                    player.src = previewUrl;
                    result.append(player);
                }
            } catch {
                if (!operation.signal.aborted) previewError.hidden = false;
            } finally {
                if (!operation.signal.aborted) previewLoading.hidden = true;
            }
        }

        find('[data-task-file-preview-download]').addEventListener('click', () => withFreshFile(previewId, downloadFile));
        find('[data-task-file-close]').addEventListener('click', () => dialog.close());
        dialog.addEventListener('close', () => {
            previewRequest?.abort();
            if (previewUrl) URL.revokeObjectURL(previewUrl);
            previewUrl = null;
            result.replaceChildren();
        });
        void reloadList();
    }

    const scan = () => document.querySelectorAll('[data-task-files]:not([data-initialized])').forEach(initialize);
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', scan);
    else scan();
    document.addEventListener('hrms:page-ready', scan);
})();
