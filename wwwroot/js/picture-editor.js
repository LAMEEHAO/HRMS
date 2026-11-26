(() => {
    'use strict';
    if (window.hrmsPictureEditor) { window.hrmsPictureEditor.attach(); return; }
    const clamp = n => Math.min(1, Math.max(-1, n));
    function attach() {
        for (const root of document.querySelectorAll('[data-picture-editor]')) {
            if (root.dataset.bound) continue; root.dataset.bound = 'true';
            const find = name => root.querySelector('[data-picture-' + name + ']');
            const dialog = root.querySelector('dialog'), form = find('form'), canvas = find('canvas'), preview = find('preview');
            const file = find('file'), zoom = find('zoom'), panX = find('pan-x'), panY = find('pan-y'), rotation = find('rotation');
            const fit = find('fit'), wide = find('wide'), status = find('status'), save = find('save');
            let image = null, objectUrl = null, busy = false, sequence = 0, drag = null;
            function geometry() {
                const turn = Number(rotation.value), swapped = turn === 90 || turn === 270;
                const w = swapped ? image.naturalHeight : image.naturalWidth, h = swapped ? image.naturalWidth : image.naturalHeight;
                const scale = (fit?.checked ? Math.min(canvas.width / w, canvas.height / h) : Math.max(canvas.width / w, canvas.height / h)) * Number(zoom.value);
                return { scale, maxX: Math.max(0, (w * scale - canvas.width) / 2), maxY: Math.max(0, (h * scale - canvas.height) / 2) };
            }
            function draw() {
                canvas.width = 512; canvas.height = wide?.value === 'true' ? 256 : 512;
                const ctx = canvas.getContext('2d'); ctx.clearRect(0, 0, canvas.width, canvas.height);
                preview.width = wide?.value === 'true' ? 160 : 96; preview.height = wide?.value === 'true' ? 80 : 96;
                const pc = preview.getContext('2d'); pc.clearRect(0, 0, preview.width, preview.height);
                find('placeholder').hidden = !!image; save.disabled = busy || !image;
                if (!image) return;
                const g = geometry(); ctx.save(); ctx.translate(canvas.width / 2 + Number(panX.value) * g.maxX, canvas.height / 2 + Number(panY.value) * g.maxY);
                ctx.rotate(Number(rotation.value) * Math.PI / 180); ctx.scale(g.scale, g.scale);
                ctx.drawImage(image, -image.naturalWidth / 2, -image.naturalHeight / 2); ctx.restore(); pc.drawImage(canvas, 0, 0, preview.width, preview.height);
            }
            function reset() { zoom.value = '1'; panX.value = panY.value = rotation.value = '0'; if (fit) fit.checked = true; if (wide) wide.value = 'false'; draw(); }
            function clear() { sequence++; if (objectUrl) URL.revokeObjectURL(objectUrl); objectUrl = null; image = null; file.value = ''; status.textContent = ''; reset(); }
            function setBusy(value) { busy = value; for (const button of root.querySelectorAll('button')) button.disabled = value; for (const input of [file, zoom, panX, panY, fit, wide].filter(Boolean)) input.disabled = value; save.disabled = value || !image; }
            find('open').disabled = false;
            find('open').addEventListener('click', () => { clear(); dialog.showModal(); file.focus(); });
            for (const button of root.querySelectorAll('[data-picture-cancel]')) button.addEventListener('click', () => { if (!busy) dialog.close(); });
            dialog.addEventListener('cancel', event => { if (busy) event.preventDefault(); });
            dialog.addEventListener('close', () => { clear(); find('open').focus({ preventScroll: true }); });
            file.addEventListener('change', () => {
                const selected = file.files?.[0]; image = null; if (objectUrl) URL.revokeObjectURL(objectUrl); objectUrl = null;
                status.textContent = ''; reset(); const current = ++sequence;
                if (!selected) return;
                if (!/\.(jpe?g|png|webp)$/i.test(selected.name) || selected.size > 5 * 1024 * 1024 || selected.size === 0) { status.textContent = t('Choose a JPG, PNG or WebP image up to 5 MB.'); return; }
                const candidate = new Image(); objectUrl = URL.createObjectURL(selected);
                candidate.onload = () => {
                    if (current !== sequence) return;
                    if (candidate.naturalWidth < 32 || candidate.naturalHeight < 32 || candidate.naturalWidth > 8000 || candidate.naturalHeight > 8000 || candidate.naturalWidth * candidate.naturalHeight > 16000000) { status.textContent = t('Choose an image from 32 to 8,000 pixels per side, up to 16 megapixels.'); return; }
                    image = candidate; draw();
                };
                candidate.onerror = () => { if (current === sequence) status.textContent = t('This image cannot be opened. Try another JPG, PNG or WebP.'); };
                candidate.src = objectUrl;
            });
            for (const input of [zoom, panX, panY, fit, wide].filter(Boolean)) input.addEventListener('input', draw);
            find('rotate').addEventListener('click', () => { rotation.value = String((Number(rotation.value) + 90) % 360); panX.value = panY.value = '0'; draw(); });
            find('reset').addEventListener('click', reset);
            canvas.addEventListener('pointerdown', event => { if (!image || busy) return; drag = { x: event.clientX, y: event.clientY, panX: Number(panX.value), panY: Number(panY.value) }; canvas.setPointerCapture(event.pointerId); });
            canvas.addEventListener('pointermove', event => { if (!drag) return; const rect = canvas.getBoundingClientRect(), g = geometry(); panX.value = String(clamp(drag.panX + (event.clientX - drag.x) * canvas.width / rect.width / (g.maxX || Infinity))); panY.value = String(clamp(drag.panY + (event.clientY - drag.y) * canvas.height / rect.height / (g.maxY || Infinity))); draw(); });
            for (const name of ['pointerup', 'pointercancel', 'lostpointercapture']) canvas.addEventListener(name, () => drag = null);
            form.addEventListener('submit', async event => {
                event.preventDefault(); event.stopPropagation(); if (!image || busy) return;
                const data = new FormData(form); setBusy(true); status.textContent = t('Validating and saving picture…');
                try {
                    const response = await fetch(form.action, { method: 'POST', body: data, credentials: 'same-origin', headers: { Accept: 'application/json' } });
                    if (response.redirected || !response.headers.get('content-type')?.includes('application/json')) throw new Error('Your session or access changed. Refresh the page and sign in again if needed.');
                    const result = await response.json(); if (!response.ok) throw new Error(result.error || t('The picture could not be saved. Check your permissions and try again.'));
                    if (!/^\/ProfileImages\/[a-f0-9]{32}$/.test(result.url)) throw new Error(t('Unexpected picture response. Refresh the page to check its status.'));
                    if (!root.isConnected) return;
                    const owner = root.dataset.pictureKind + '-' + root.dataset.pictureId;
                    for (const target of document.querySelectorAll('[data-picture-owner="' + owner + '"]')) {
                        const picture = document.createElement('img'); picture.src = result.url; picture.alt = ''; picture.referrerPolicy = 'no-referrer';
                        target.replaceChildren(picture); target.classList.remove('initials'); target.classList.add('has-image');
                        if (target.tagName === 'BUTTON') { target.disabled = false; target.title = t('View full picture'); }
                    }
                    form.querySelector('[name="version"]').value = result.version;
                    if (root.dataset.pictureKind === 'company') {
                        const companyForm = document.querySelector('form[data-smooth-submit="company"]');
                        const logo = companyForm?.querySelector('[name="Input.LogoUrl"]'), version = companyForm?.querySelector('[name="Input.RowVersion"]');
                        if (logo) logo.value = result.url; if (version) version.value = result.version;
                    }
                    find('feedback').textContent = root.dataset.pictureKind === 'company' ? t('Company logo updated.') : t('Profile picture updated.');
                    setBusy(false); dialog.close();
                    root.dispatchEvent(new CustomEvent('hrms:picture-saved', { bubbles: true }));
                } catch (error) { status.textContent = error.message || t('Could not confirm the upload. Refresh the page to check the saved picture.'); }
                finally { setBusy(false); }
            });
            window.addEventListener('pagehide', () => { if (objectUrl) URL.revokeObjectURL(objectUrl); });
            draw();
        }
    }
    window.hrmsPictureEditor = { attach }; document.addEventListener('hrms:page-ready', attach); attach();
})();
