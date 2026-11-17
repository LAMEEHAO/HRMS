(() => {
    'use strict';
    if (window.hrmsPhotoViewer) return;
    const dialog = document.querySelector('[data-photo-dialog]'); if (!dialog) return;
    const image = dialog.querySelector('[data-photo-image]'), stage = dialog.querySelector('[data-photo-stage]');
    const zoom = dialog.querySelector('[data-photo-zoom]'), fit = dialog.querySelector('[data-photo-fit]');
    const status = dialog.querySelector('[data-photo-status]'), title = dialog.querySelector('[data-photo-title]'), output = dialog.querySelector('[data-photo-scale]');
    let trigger = null, loaded = false, sequence = 0;
    function safeSource(value) {
        try {
            const url = new URL(value, location.origin);
            if (!['https:', 'http:'].includes(url.protocol) || url.username || url.password) return null;
            if (url.origin === location.origin && !/^\/ProfileImages\/[a-f0-9]{32}$/.test(url.pathname) && !url.pathname.startsWith('/uploads/')) return null;
            return url.href;
        } catch { return null; }
    }
    function size() {
        if (!loaded) return;
        const scale = Math.min(1, Math.max(1, stage.clientWidth - 32) / image.naturalWidth, Math.max(1, stage.clientHeight - 32) / image.naturalHeight);
        image.style.width = Math.round(image.naturalWidth * scale * Number(zoom.value)) + 'px';
        image.style.height = 'auto'; output.value = Math.round(Number(zoom.value) * 100) + '%';
    }
    function close() { if (dialog.open) dialog.close(); }
    function cleanup() {
        sequence++; loaded = false; image.onload = image.onerror = null; image.removeAttribute('src'); image.hidden = true;
        status.textContent = ''; zoom.value = '1'; zoom.disabled = fit.disabled = true; output.value = '100%';
    }
    document.addEventListener('click', event => {
        const button = event.target.closest?.('[data-photo-viewer]'); if (!button || button.disabled) return;
        const thumbnail = button.querySelector('img'), source = thumbnail && safeSource(thumbnail.currentSrc || thumbnail.src);
        if (!source) return;
        event.preventDefault(); event.stopPropagation(); cleanup(); trigger = button;
        const current = sequence; const name = button.dataset.photoName || t('Employee');
        title.textContent = name; image.alt = t('Profile picture for {0}', name); status.textContent = t('Loading picture…');
        image.onload = () => {
            if (current !== sequence || !dialog.open) return;
            loaded = true; image.hidden = false; status.textContent = ''; zoom.disabled = fit.disabled = false; size();
        };
        image.onerror = () => {
            if (current !== sequence || !dialog.open) return;
            image.hidden = true; loaded = false; zoom.disabled = fit.disabled = true;
            status.textContent = t('This picture is unavailable or your access has changed. Refresh the page and try again.');
        };
        dialog.showModal(); dialog.querySelector('[data-photo-close]').focus(); image.src = source;
    });
    for (const button of dialog.querySelectorAll('[data-photo-close]')) button.addEventListener('click', close);
    dialog.addEventListener('close', () => {
        cleanup();
        if (trigger?.isConnected) {
            const target = trigger.getClientRects().length ? trigger : trigger.closest('details')?.querySelector('summary');
            target?.focus({ preventScroll: true });
        }
        trigger = null;
    });
    zoom.addEventListener('input', size);
    fit.addEventListener('click', () => { zoom.value = '1'; stage.scrollTop = stage.scrollLeft = 0; size(); });
    window.addEventListener('resize', size);
    document.addEventListener('hrms:page-ready', close);
    window.addEventListener('pagehide', () => { close(); cleanup(); });
    window.hrmsPhotoViewer = { close };
})();
