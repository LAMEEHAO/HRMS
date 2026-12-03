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
                return { scale, maxX: Math.max((w * scale - canvas.width) / 2, canvas.width / 4), maxY: Math.max((h * scale - canvas.height) / 2, canvas.height / 4) };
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
            for (const input of [zoom, panX, panY, fit, wide].filter(Boolean)) { input.addEventListener('input', draw); input.addEventListener('change', draw); }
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
                    for (const sibling of document.querySelectorAll('[data-picture-editor]')) {
                        if (sibling === root || sibling.dataset?.pictureKind !== root.dataset.pictureKind || sibling.dataset?.pictureId !== root.dataset.pictureId) continue;
                        const siblingVersion = sibling.querySelector?.('[name="version"]');
                        if (siblingVersion) siblingVersion.value = result.version;
                    }
                    if (root.dataset.pictureKind === 'company') {
                        const companyForm = document.querySelector('form[data-smooth-submit="company"]');
                        const logo = companyForm?.querySelector('[name="Input.LogoUrl"]'), version = companyForm?.querySelector('[name="Input.RowVersion"]');
                        if (logo) logo.value = result.url; if (version) version.value = result.version;
                    } else if (root.dataset.pictureKind === 'employee') {
                        const empForm = document.querySelector('form[data-employee-form]');
                        const empId = empForm?.querySelector?.('[name="Input.Id"]');
                        const empVersion = empForm?.querySelector?.('[name="Input.RowVersion"]');
                        if (empVersion && (!empId || empId.value === root.dataset.pictureId)) empVersion.value = result.version;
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
        attachNewPhoto();
    }
    function attachNewPhoto() {
        for (const root of document.querySelectorAll('[data-new-photo-editor]')) {
            if (!root || root.dataset?.newPhotoBound || !root.querySelector?.('[data-new-photo-open]')) continue;
            root.dataset.newPhotoBound = 'true';
            const find = name => root.querySelector('[data-new-photo-' + name + ']');
            const dialog = root.querySelector('dialog');
            const openBtn = find('open'), openLabel = find('open-label'), removeBtn = find('remove');
            const fallback = find('fallback'), realFile = find('real-file'), picker = find('picker');
            const hiddenRot = find('rotation'), hiddenZoom = find('zoom'), hiddenPanX = find('pan-x'), hiddenPanY = find('pan-y');
            const canvas = find('canvas'), preview = find('preview'), thumb = find('thumb'), placeholderBox = find('placeholder-box');
            const sliderZoom = find('slider-zoom'), sliderPanX = find('slider-pan-x'), sliderPanY = find('slider-pan-y');
            const status = find('status'), feedback = find('feedback'), applyBtn = find('apply');
            let draftFile = null, draftImage = null, draftUrl = null, draftRotation = 0, sequence = 0, drag = null;
            let appliedFile = null, appliedImage = null, appliedUrl = null, appliedCrop = { rotation: 0, zoom: 1, panX: 0, panY: 0 };

            if (fallback) fallback.hidden = true;
            openBtn.disabled = false;

            function geometry(img, rot, zoomVal) {
                const swapped = rot === 90 || rot === 270;
                const w = swapped ? img.naturalHeight : img.naturalWidth, h = swapped ? img.naturalWidth : img.naturalHeight;
                const scale = Math.max(canvas.width / w, canvas.height / h) * zoomVal;
                return { scale, maxX: Math.max((w * scale - canvas.width) / 2, canvas.width / 4), maxY: Math.max((h * scale - canvas.height) / 2, canvas.height / 4) };
            }
            function renderTo(targetCanvas, img, rot, zoomVal, px, py) {
                const ctx = targetCanvas.getContext('2d');
                ctx.clearRect(0, 0, targetCanvas.width, targetCanvas.height);
                if (!img) return;
                const g = geometry(img, rot, zoomVal);
                const ratio = targetCanvas.width / canvas.width;
                ctx.save();
                ctx.translate((canvas.width / 2 + px * g.maxX) * ratio, (canvas.height / 2 + py * g.maxY) * ratio);
                ctx.rotate(rot * Math.PI / 180);
                ctx.scale(g.scale * ratio, g.scale * ratio);
                ctx.drawImage(img, -img.naturalWidth / 2, -img.naturalHeight / 2);
                ctx.restore();
            }
            function draw() {
                const rot = draftRotation, zoomVal = Number(sliderZoom.value), px = Number(sliderPanX.value), py = Number(sliderPanY.value);
                renderTo(canvas, draftImage, rot, zoomVal, px, py);
                const pc = preview.getContext('2d'); pc.clearRect(0, 0, preview.width, preview.height);
                find('placeholder').hidden = !!draftImage;
                applyBtn.disabled = !draftImage;
                if (draftImage) pc.drawImage(canvas, 0, 0, preview.width, preview.height);
            }
            function resetSliders() { draftRotation = 0; sliderZoom.value = '1'; sliderPanX.value = sliderPanY.value = '0'; draw(); }
            function revokeDraft() { if (draftUrl && draftUrl !== appliedUrl) URL.revokeObjectURL(draftUrl); draftUrl = null; }
            function clearDraft() { sequence++; revokeDraft(); draftFile = null; draftImage = null; picker.value = ''; status.textContent = ''; resetSliders(); }

            openBtn.addEventListener('click', () => {
                clearDraft();
                if (appliedImage && appliedFile) {
                    draftFile = appliedFile; draftImage = appliedImage; draftUrl = appliedUrl;
                    draftRotation = appliedCrop.rotation;
                    sliderZoom.value = String(appliedCrop.zoom);
                    sliderPanX.value = String(appliedCrop.panX);
                    sliderPanY.value = String(appliedCrop.panY);
                    draw();
                }
                dialog.showModal();
                picker.focus();
            });
            for (const button of root.querySelectorAll('[data-new-photo-cancel]')) button.addEventListener('click', () => dialog.close());
            dialog.addEventListener('close', () => { clearDraft(); openBtn.focus({ preventScroll: true }); });

            picker.addEventListener('change', () => {
                const selected = picker.files?.[0];
                revokeDraft(); draftFile = null; draftImage = null; status.textContent = ''; resetSliders();
                const current = ++sequence;
                if (!selected) return;
                if (!/\.(jpe?g|png|webp)$/i.test(selected.name) || selected.size > 5 * 1024 * 1024 || selected.size === 0) {
                    status.textContent = t('Choose a JPG, PNG or WebP image up to 5 MB.'); return;
                }
                const candidate = new Image(); const nextUrl = URL.createObjectURL(selected); draftUrl = nextUrl;
                candidate.onload = () => {
                    if (current !== sequence) { URL.revokeObjectURL(nextUrl); return; }
                    if (candidate.naturalWidth < 32 || candidate.naturalHeight < 32 || candidate.naturalWidth > 8000 || candidate.naturalHeight > 8000 || candidate.naturalWidth * candidate.naturalHeight > 16000000) {
                        status.textContent = t('Choose an image from 32 to 8,000 pixels per side, up to 16 megapixels.');
                        revokeDraft(); return;
                    }
                    draftFile = selected; draftImage = candidate; draw();
                };
                candidate.onerror = () => { if (current === sequence) { status.textContent = t('This image cannot be opened. Try another JPG, PNG or WebP.'); revokeDraft(); } };
                candidate.src = nextUrl;
            });

            for (const input of [sliderZoom, sliderPanX, sliderPanY]) { input.addEventListener('input', draw); input.addEventListener('change', draw); }
            find('rotate').addEventListener('click', () => { draftRotation = (draftRotation + 90) % 360; sliderPanX.value = sliderPanY.value = '0'; draw(); });
            find('reset').addEventListener('click', resetSliders);
            canvas.addEventListener('pointerdown', event => { if (!draftImage) return; drag = { x: event.clientX, y: event.clientY, panX: Number(sliderPanX.value), panY: Number(sliderPanY.value) }; canvas.setPointerCapture(event.pointerId); });
            canvas.addEventListener('pointermove', event => {
                if (!drag || !draftImage) return;
                const rect = canvas.getBoundingClientRect(), g = geometry(draftImage, draftRotation, Number(sliderZoom.value));
                sliderPanX.value = String(clamp(drag.panX + (event.clientX - drag.x) * canvas.width / rect.width / (g.maxX || Infinity)));
                sliderPanY.value = String(clamp(drag.panY + (event.clientY - drag.y) * canvas.height / rect.height / (g.maxY || Infinity)));
                draw();
            });
            for (const name of ['pointerup', 'pointercancel', 'lostpointercapture']) canvas.addEventListener(name, () => drag = null);

            applyBtn.addEventListener('click', () => {
                if (!draftImage || !draftFile) return;
                if (typeof DataTransfer !== 'undefined') {
                    const dt = new DataTransfer(); dt.items.add(draftFile); realFile.files = dt.files;
                }
                if (appliedUrl && appliedUrl !== draftUrl) URL.revokeObjectURL(appliedUrl);
                appliedFile = draftFile; appliedImage = draftImage; appliedUrl = draftUrl;
                appliedCrop = { rotation: draftRotation, zoom: Number(sliderZoom.value), panX: Number(sliderPanX.value), panY: Number(sliderPanY.value) };
                hiddenRot.value = String(appliedCrop.rotation);
                hiddenZoom.value = String(appliedCrop.zoom);
                hiddenPanX.value = String(appliedCrop.panX);
                hiddenPanY.value = String(appliedCrop.panY);
                renderTo(thumb, appliedImage, appliedCrop.rotation, appliedCrop.zoom, appliedCrop.panX, appliedCrop.panY);
                thumb.hidden = false; if (placeholderBox) placeholderBox.hidden = true;
                removeBtn.hidden = false;
                if (openLabel) openLabel.textContent = openLabel.dataset.labelChange || 'Change picture';
                feedback.textContent = t('Photo ready. It will be saved when you submit the form.');
                dialog.close();
            });

            removeBtn.addEventListener('click', () => {
                if (appliedUrl) URL.revokeObjectURL(appliedUrl);
                appliedFile = null; appliedImage = null; appliedUrl = null;
                appliedCrop = { rotation: 0, zoom: 1, panX: 0, panY: 0 };
                realFile.value = '';
                hiddenRot.value = '0'; hiddenZoom.value = '1'; hiddenPanX.value = '0'; hiddenPanY.value = '0';
                thumb.hidden = true; if (placeholderBox) placeholderBox.hidden = false;
                removeBtn.hidden = true;
                if (openLabel) openLabel.textContent = openLabel.dataset.labelUpload || 'Upload photo';
                feedback.textContent = '';
            });

            window.addEventListener('pagehide', () => { revokeDraft(); if (appliedUrl) URL.revokeObjectURL(appliedUrl); });
        }
    }
    window.hrmsPictureEditor = { attach }; document.addEventListener('hrms:page-ready', attach); attach();
})();
