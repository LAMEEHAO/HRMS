(() => {
    if (window.hrmsEnameCardReady) return;
    window.hrmsEnameCardReady = true;

    const translate = key => typeof window.t === 'function' ? window.t(key) : key;
    const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)');
    class CardLogoError extends Error {}

    function saveFile(blob, filename) {
        const url = URL.createObjectURL(blob);
        const link = document.createElement('a');
        link.href = url;
        link.download = filename;
        document.body.append(link);
        link.click();
        link.remove();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    }

    function shareUrl(modal, card, colour) {
        const payload = { card, colour, brand: modal.dataset.brandColour, accent: modal.dataset.brandAccent };
        const bytes = new TextEncoder().encode(JSON.stringify(payload));
        const base64 = btoa(Array.from(bytes, byte => String.fromCharCode(byte)).join(''));
        const url = new URL(modal.dataset.sharePage, location.origin);
        // The fragment is read by the recipient's browser and never sent to HRMS.
        url.hash = base64.replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
        return url.href;
    }

    function attach() {
        const modal = document.getElementById('enameCardModal');
        document.body.classList.toggle('ename-modal-open', modal?.open === true);
        if (!modal || modal.dataset.ready) return;
        modal.dataset.ready = 'true';
        const qrDialog = document.querySelector('.ename-qr-dialog');
        const preview = modal.querySelector('.ename-preview');
        const scene = modal.querySelector('.ename-card-scene');
        const tilt = modal.querySelector('.ename-card-tilt');
        const flipper = modal.querySelector('#enameCardFlipper');
        const qr = modal.querySelector('.ename-qr-img');
        const logo = modal.querySelector('[data-ename-logo]');
        const watermark = modal.querySelector('[data-ename-watermark]');
        const tabs = [...modal.querySelectorAll('[data-ename-face]')];
        const toast = modal.querySelector('.ename-toast');
        const download = modal.querySelector('.ename-export-main');
        const exportOptions = modal.querySelector('.ename-export-options');
        const owner = modal.querySelector('#enameModalOwner').textContent.trim();
        const staffName = owner.replace(/[^\p{L}\p{M}\p{N}_-]+/gu, '_').replace(/^_+|_+$/g, '') || 'Staff';
        const vcard = flipper.dataset.vcard;
        let trigger;
        let qrTrigger;
        let toastTimer;
        let shine;
        let current = 'contact';
        let exporting = false;
        const share = modal.querySelector('[data-ename-action=share]');
        share.hidden = typeof navigator.share !== 'function';

        function notify(message) {
            clearTimeout(toastTimer);
            toast.textContent = translate(message);
            toastTimer = setTimeout(() => { toast.textContent = ''; }, 3200);
        }

        function sweep(delay) {
            clearTimeout(shine);
            scene.classList.remove('is-shining');
            if (!reducedMotion.matches) shine = setTimeout(() => scene.classList.add('is-shining'), delay);
        }

        const colours = bindColours(modal, flipper, reducedMotion, () => sweep(40));

        function showFace(side, animate = true) {
            const changed = current !== side;
            current = side;
            const contact = current === 'contact';
            if (!animate) flipper.dataset.reset = '';
            flipper.classList.toggle('is-flipped', contact);
            for (const tab of tabs) tab.setAttribute('aria-pressed', String(tab.dataset.enameFace === side));
            for (const face of flipper.querySelectorAll('.ename-card-face')) {
                const active = face.classList.contains(contact ? 'ename-card-face-back' : 'ename-card-face-front');
                face.inert = !active;
                face.setAttribute('aria-hidden', String(!active));
            }
            if (!animate) requestAnimationFrame(() => requestAnimationFrame(() => { delete flipper.dataset.reset; }));
            if (!changed || !animate || reducedMotion.matches) return;
            sweep(360);
        }

        const flip = () => showFace(current === 'contact' ? 'brand' : 'contact');
        const resetTilt = () => {
            tilt.style.removeProperty('--tilt-x');
            tilt.style.removeProperty('--tilt-y');
        };

        async function open(button) {
            trigger = button;
            colours.syncTheme();
            showFace('contact', false);
            scene.classList.remove('is-shining');
            resetTilt();
            preview.setAttribute('aria-busy', 'true');
            modal.showModal();
            document.body.classList.add('ename-modal-open');
            const [resolveLogo, resolveQr] = await Promise.allSettled([
                logo ? logo.decode() : Promise.reject(),
                qr ? qr.decode() : Promise.resolve()
            ]);
            if (!modal.open) return;
            modal.querySelector('[data-ename-logo-help]').hidden = resolveLogo.status === 'fulfilled';
            if (watermark && resolveLogo.status === 'fulfilled') watermark.src = logo.currentSrc || logo.src;
            if (qr && resolveQr.status === 'rejected') {
                qr.closest('.ename-back-qr-zone').hidden = true;
                modal.querySelector('.ename-missing-qr').hidden = false;
            }
            preview.setAttribute('aria-busy', 'false');
        }

        document.querySelectorAll('[data-ename-open]').forEach(button => {
            button.addEventListener('click', () => open(button));
        });
        modal.addEventListener('close', () => {
            clearTimeout(shine);
            clearTimeout(toastTimer);
            toast.textContent = '';
            document.body.classList.remove('ename-modal-open');
            trigger?.focus();
        });
        qrDialog.addEventListener('close', () => qrTrigger?.focus());
        modal.querySelector('[data-ename-close]').addEventListener('click', () => modal.close());
        qrDialog.querySelector('[data-ename-qr-close]').addEventListener('click', () => qrDialog.close());
        for (const dialog of [modal, qrDialog]) {
            dialog.addEventListener('click', event => {
                if (event.target !== dialog) return;
                const box = dialog.getBoundingClientRect();
                if (event.clientX < box.left || event.clientX > box.right || event.clientY < box.top || event.clientY > box.bottom) dialog.close();
            });
        }

        modal.addEventListener('keydown', event => {
            const onPreview = event.target.closest('.ename-card-scene, .ename-faces');
            if (!onPreview) return;
            if (event.key === 'ArrowLeft' || event.key === 'ArrowRight') {
                event.preventDefault();
                flip();
                if (event.target.matches('[data-ename-face]')) tabs.find(tab => tab.dataset.enameFace === current)?.focus();
            } else if (event.target === scene && (event.key === ' ' || event.key === 'Enter')) {
                event.preventDefault();
                flip();
            }
        });
        scene.addEventListener('pointermove', event => {
            if (event.pointerType !== 'mouse' || reducedMotion.matches) return;
            const rect = scene.getBoundingClientRect();
            const angle = ratio => Math.max(-6, Math.min(6, (ratio - .5) * 12));
            tilt.style.setProperty('--tilt-x', `${-angle((event.clientY - rect.top) / rect.height)}deg`);
            tilt.style.setProperty('--tilt-y', `${angle((event.clientX - rect.left) / rect.width)}deg`);
        });
        scene.addEventListener('pointerleave', resetTilt);

        async function exportCard(side) {
            if (exporting) return;
            const format = modal.querySelector('[name=ename-format]:checked').value;
            const both = side === 'both' || side === 'pdf';
            const extension = side === 'pdf' ? 'pdf' : side === 'both' && format === 'pdf' ? 'png' : format;
            const sides = both ? ['front', 'back'] : [side === 'current' ? (current === 'contact' ? 'back' : 'front') : side];
            exportOptions.hidePopover();
            // Keep focus on an available control while capture runs.
            download.focus({ preventScroll: true });
            download.setAttribute('aria-busy', 'true');
            exporting = true;
            const exportPalette = colours.palette;
            try {
                await document.fonts.ready;
                const exportLogo = sides.includes('front') ? await loadExportLogo(logo) : null;
                const faces = [];
                for (const face of sides) {
                    faces.push(await renderCardImage(flipper.querySelector('.ename-card-face-' + face), exportLogo, exportPalette));
                }
                let blob;
                if (extension === 'pdf') blob = await createCardPdf(faces);
                else {
                    const canvas = both ? stackCardFaces(...faces) : faces[0];
                    const mimeType = extension === 'jpg' ? 'image/jpeg' : 'image/png';
                    blob = await new Promise(resolve => canvas.toBlob(resolve, mimeType, extension === 'jpg' ? .95 : undefined));
                    if (blob?.type !== mimeType) throw new Error('Card capture returned the wrong type');
                }
                if (!modal.open) return;
                saveFile(blob, `${staffName}_NameCard_${both ? 'both' : sides[0]}.${extension}`);
                notify('Download started');
            } catch (error) {
                if (modal.open) notify(error instanceof CardLogoError ?
                    'The company logo could not be loaded. Contact HR for help.' : 'Could not download the business card. Please try again.');
            } finally {
                download.removeAttribute('aria-busy');
                exporting = false;
            }
        }

        async function copy(value, message) {
            try {
                await navigator.clipboard.writeText(value);
                notify(message);
            } catch {
                notify('Could not copy to the clipboard.');
            }
        }

        modal.addEventListener('click', async event => {
            const button = event.target.closest('button');
            const side = button?.dataset.enameFace;
            if (side) { showFace(side); return; }
            if (button?.hasAttribute('data-ename-qr-open')) {
                qrTrigger = button;
                qrDialog.querySelector('img').src = qr.currentSrc || qr.src;
                qrDialog.showModal();
                return;
            }
            if (button?.dataset.enameCopy) {
                await copy(button.dataset.enameCopy, 'Copied');
                return;
            }
            if (button?.dataset.enameExport) {
                await exportCard(button.dataset.enameExport);
                return;
            }
            switch (button?.dataset.enameAction) {
                case 'save':
                    saveFile(new Blob([vcard], { type: 'text/vcard;charset=utf-8' }), staffName + '.vcf');
                    notify('Contact saved');
                    return;
                case 'link':
                    await copy(shareUrl(modal, vcard, colours.display), 'Link copied');
                    return;
                case 'email':
                    location.href = 'mailto:?subject=' + encodeURIComponent(owner + ' · ' + translate('Digital business card')) +
                        '&body=' + encodeURIComponent(shareUrl(modal, vcard, colours.display));
                    notify('Email draft requested');
                    return;
                case 'share':
                    try {
                        await navigator.share({ title: owner, url: shareUrl(modal, vcard, colours.display) });
                        notify('Card shared');
                    } catch (error) {
                        if (error.name !== 'AbortError') notify('Could not share the card. Try Copy card link.');
                    }
                    return;
                case 'print':
                    notify('Print dialog opened');
                    window.print();
                    return;
            }
            if (event.target.closest('.ename-card-scene') && !event.target.closest('a, button')) flip();
        });
    }

    function bindColours(modal, flipper, reducedMotion, sweep) {
        const group = modal.querySelector('.ename-colour-choices');
        const buttons = [...group.querySelectorAll('[role=radio]')];
        const custom = buttons.at(-1);
        const popup = modal.querySelector('.ename-colour-options');
        const picker = popup.querySelector('[data-ename-picker]');
        const hex = popup.querySelector('[data-ename-hex]');
        const reset = modal.querySelector('[data-ename-colour-reset]');
        const warning = modal.querySelector('[data-ename-colour-warning]');
        const key = modal.dataset.colourKey;
        const brand = enamePalette.normalize(modal.dataset.brandColour) ?? '#0f172a';
        const accent = modal.dataset.brandAccent;
        let saved = null;
        try { saved = enamePalette.normalize(localStorage.getItem(key)); } catch { /* Storage can be disabled. */ }
        const root = document.documentElement;
        // Use the same preset swatch colours as the HRMS theme menu.
        for (const button of buttons.filter(button => button.dataset.enameTheme)) {
            const rgb = getComputedStyle(button.firstElementChild).backgroundColor.match(/\d+/g);
            if (rgb?.length >= 3)
                button.dataset.enameColour = '#' + rgb.slice(0, 3).map(channel => Number(channel).toString(16).padStart(2, '0')).join('');
        }
        let systemColour = brand;
        let display;
        let palette;
        let outgoing;

        function render(value, animate) {
            const colour = value ?? systemColour;
            const changed = display !== colour;
            if (changed && animate && !reducedMotion.matches) {
                outgoing?.remove();
                const face = flipper.querySelector('.ename-card-face[aria-hidden=false]');
                if (face) {
                    outgoing = face.cloneNode(true);
                    outgoing.removeAttribute('id');
                    outgoing.querySelectorAll('[id]').forEach(node => node.removeAttribute('id'));
                    outgoing.classList.add('ename-outgoing-colour');
                    outgoing.setAttribute('aria-hidden', 'true');
                    outgoing.setAttribute('data-html2canvas-ignore', '');
                    outgoing.inert = true;
                    enamePalette.apply(outgoing, palette);
                    flipper.append(outgoing);
                    const layer = outgoing;
                    layer.animate([{ opacity: 1 }, { opacity: 0 }], { duration: 250, easing: 'ease-out' })
                        .finished.then(() => layer.remove(), () => layer.remove());
                }
                sweep();
            }
            display = colour;
            palette = enamePalette.derive(colour, brand, accent);
            enamePalette.apply(flipper, palette);
            custom.style.setProperty('--swatch', colour);
            custom.style.setProperty('--custom-check', enamePalette.contrast(colour, '#ffffff') >= 4.5 ? '#ffffff' : '#000000');
            warning.hidden = !palette.warning || buttons.some(button => button.dataset.enameColour === colour);
        }

        function updateSwatches(preferred) {
            const active = preferred
                ?? (saved === null ? buttons.find(button => button.dataset.enameTheme === root.dataset.theme) : null)
                ?? buttons.find(button => button.dataset.enameColour === display) ?? custom;
            for (const button of buttons) {
                button.setAttribute('aria-checked', String(button === active));
                button.tabIndex = button === active ? 0 : -1;
            }
            reset.hidden = saved === null;
        }

        function save(value, button) {
            saved = value;
            render(value, true);
            updateSwatches(button);
            try {
                if (value === null) localStorage.removeItem(key);
                else localStorage.setItem(key, value);
            } catch { /* The choice still applies in this modal. */ }
        }

        function previewHex() {
            const valid = enamePalette.normalize(hex.value);
            hex.setCustomValidity(valid ? '' : translate('Enter a six-digit hex colour.'));
            if (!valid) return;
            picker.value = valid;
            render(valid, true);
        }

        group.addEventListener('click', event => {
            const button = event.target.closest('[data-ename-colour]');
            if (button && button !== custom) save(button.dataset.enameColour, button);
        });
        group.addEventListener('keydown', event => {
            const index = buttons.indexOf(event.target);
            const offset = ['ArrowRight', 'ArrowDown'].includes(event.key) ? 1 :
                ['ArrowLeft', 'ArrowUp'].includes(event.key) ? -1 : 0;
            if (index < 0 || offset === 0) return;
            event.preventDefault();
            const next = buttons[(index + offset + buttons.length) % buttons.length];
            for (const button of buttons) button.tabIndex = button === next ? 0 : -1;
            next.focus();
            if (next !== custom) save(next.dataset.enameColour, next);
        });
        popup.addEventListener('beforetoggle', event => {
            if (event.newState === 'open') {
                hex.value = picker.value = display;
                hex.setCustomValidity('');
            } else render(saved, true);
        });
        picker.addEventListener('input', () => {
            hex.value = picker.value;
            previewHex();
        });
        hex.addEventListener('input', previewHex);
        function applyCustom() {
            previewHex();
            if (!hex.reportValidity()) return;
            save(enamePalette.normalize(hex.value));
            popup.hidePopover();
        }
        hex.addEventListener('keydown', event => { if (event.key === 'Enter') applyCustom(); });
        popup.querySelector('[data-ename-colour-apply]').addEventListener('click', applyCustom);
        reset.addEventListener('click', () => {
            save(null);
            group.querySelector('[aria-checked=true]').focus();
        });
        function syncTheme() {
            const preset = buttons.find(button => button.dataset.enameTheme === root.dataset.theme);
            systemColour = enamePalette.normalize(preset?.dataset.enameColour)
                ?? enamePalette.normalize(getComputedStyle(root).getPropertyValue('--dash-blue'))
                ?? brand;
            render(saved, false);
            updateSwatches();
        }

        syncTheme();
        return { syncTheme, get palette() { return palette; }, get display() { return display; } };
    }

    function stackCardFaces(front, back) {
        const gap = 40 * 3;
        const canvas = document.createElement('canvas');
        canvas.width = Math.max(front.width, back.width);
        canvas.height = front.height + gap + back.height;
        const context = canvas.getContext('2d');
        context.fillStyle = '#ffffff';
        context.fillRect(0, 0, canvas.width, canvas.height);
        context.drawImage(front, (canvas.width - front.width) / 2, 0);
        context.drawImage(back, (canvas.width - back.width) / 2, front.height + gap);
        return canvas;
    }

    async function loadExportLogo(source) {
        if (!source) return null;

        // Rasterize once before capture so both faces use the same decoded logo.
        // The profile endpoint also handles company URLs that do not allow CORS.
        const original = source.currentSrc || source.src;
        const exportUrl = source.dataset.exportLogo;
        const urls = original && new URL(original, document.baseURI).origin === location.origin
            ? [original, exportUrl] : [exportUrl, original];
        for (const url of new Set(urls)) {
            if (!url) continue;
            try {
                const image = new Image();
                image.crossOrigin = 'anonymous';
                image.src = url;
                await image.decode();
                const canvas = document.createElement('canvas');
                canvas.width = image.naturalWidth;
                canvas.height = image.naturalHeight;
                canvas.getContext('2d').drawImage(image, 0, 0);
                return canvas.toDataURL('image/png');
            } catch {
                // Try the next authorized image source.
            }
        }
        throw new CardLogoError();
    }

    async function renderCardImage(face, logo, palette) {
        const width = 476;
        const height = 272;
        const scale = 3;
        let artwork;
        const images = [];
        const canvas = await window.html2canvas(face, {
            scale,
            windowWidth: 1280,
            width,
            height,
            backgroundColor: null,
            useCORS: true,
            logging: false,
            async onclone(clone, clonedFace) {
                const clonedFlipper = clone.getElementById('enameCardFlipper');
                const scene = clonedFlipper.closest('.ename-card-scene');
                scene.style.setProperty('width', width + 'px', 'important');
                scene.style.setProperty('height', height + 'px', 'important');
                enamePalette.apply(clonedFlipper, palette);
                scene.style.setProperty('max-width', 'none', 'important');
                clonedFlipper.closest('.ename-card-tilt').style.visibility = 'visible';
                // Capture the untransformed artwork at its original desktop dimensions.
                for (const element of [scene, clonedFlipper.parentElement, clonedFlipper, clonedFace]) {
                    element.style.setProperty('animation', 'none', 'important');
                    if (!element) continue;
                    element.style.setProperty('transition', 'none', 'important');
                    element.style.setProperty('transform', 'none', 'important');
                    element.style.setProperty('perspective', 'none', 'important');
                }
                clonedFace.closest('dialog').style.setProperty('animation', 'none', 'important');
                clonedFace.style.backfaceVisibility = 'visible';
                clonedFace.style.background = 'none';
                clonedFace.style.borderRadius = '0';
                const cardBounds = clonedFace.getBoundingClientRect();
                function placeForOutput(source, left, top, imageWidth, imageHeight, smooth) {
                    images.push({
                        source, smooth, x: (left - cardBounds.left) * scale, y: (top - cardBounds.top) * scale,
                        width: imageWidth * scale, height: imageHeight * scale
                    });
                }

                const logoImage = clonedFace.querySelector('[data-export-logo]');
                if (logoImage && logo) {
                    logoImage.onerror = null;
                    logoImage.removeAttribute('srcset');
                    logoImage.src = logo;
                    const watermark = clonedFace.querySelector('[data-ename-watermark]');
                    if (watermark) watermark.src = logo;
                    await Promise.all([logoImage.decode(), watermark?.decode()]);
                    logoImage.style.setProperty('display', 'block', 'important');
                    logoImage.nextElementSibling?.style.setProperty('display', 'none');

                    // Position the raster logo inside the reserved brand box.
                    // Replaced image bounds in the clone can differ from the captured layout.
                    const box = logoImage.parentElement.getBoundingClientRect();
                    if (!(cardBounds.width > 0 && cardBounds.height > 0
                        && box.width > 0 && box.height > 0)) {
                        throw new CardLogoError();
                    }
                    const fit = Math.min(box.width / logoImage.naturalWidth, box.height / logoImage.naturalHeight);
                    const width = logoImage.naturalWidth * fit;
                    const height = logoImage.naturalHeight * fit;

                    placeForOutput(logo, box.left + (box.width - width) / 2,
                        box.top + (box.height - height) / 2, width, height, true);
                    logoImage.style.visibility = 'hidden';
                }
                const qrImage = clonedFace.querySelector('.ename-qr-img');
                if (qrImage && qrImage.src) {
                    try {
                        await qrImage.decode();
                        const box = qrImage.getBoundingClientRect();
                        if (box.width > 0 && box.height > 0) {
                            placeForOutput(qrImage.src, box.left, box.top, box.width, box.height, false);
                            qrImage.style.visibility = 'hidden';
                        }
                    } catch { /* Keep the existing unavailable-QR state. */ }
                }
                for (const icon of clonedFace.querySelectorAll('svg[stroke="currentColor"]')) {
                    icon.setAttribute('stroke', clone.defaultView.getComputedStyle(icon).color);
                }

                // SVGs are rendered as standalone images and need their theme colours inlined.
                for (const element of clonedFace.querySelectorAll('svg [fill], svg [stroke], svg [stop-color]')) {
                    for (const attribute of ['fill', 'stroke', 'stop-color']) {
                        const value = element.getAttribute(attribute);
                        if (value?.startsWith('var(')) {
                            const colour = clone.defaultView.getComputedStyle(element)
                                .getPropertyValue(value.slice(4, -1)).trim();
                            if (colour) element.setAttribute(attribute, colour);
                        }
                    }
                }

                // Paint the full-size curves ourselves. Capturing SVG as a replaced
                // element can shrink its artwork inside the face's clip.
                const background = clonedFace.querySelector('.ename-card-bg-svg');
                const vector = background.cloneNode(true);
                vector.setAttribute('width', width * scale);
                vector.setAttribute('height', height * scale);
                artwork = 'data:image/svg+xml;charset=utf-8,' + encodeURIComponent(new XMLSerializer().serializeToString(vector));
                background.style.visibility = 'hidden';
            }
        });

        const backgroundImage = new Image();
        backgroundImage.src = artwork;
        await backgroundImage.decode();
        const context = canvas.getContext('2d');
        context.save();
        context.resetTransform();
        // Place the full-bleed vector and base under the captured foreground.
        context.globalCompositeOperation = 'destination-over';
        context.drawImage(backgroundImage, 0, 0, canvas.width, canvas.height);
        const dx = Math.sqrt(3) / 2;
        const dy = .5;
        const halfLength = (canvas.width * dx + canvas.height * dy) / 2;
        const midX = canvas.width / 2;
        const midY = canvas.height / 2;
        const base = context.createLinearGradient(midX - dx * halfLength, midY - dy * halfLength,
            midX + dx * halfLength, midY + dy * halfLength);
        base.addColorStop(0, palette.values['--ename-main']);
        base.addColorStop(1, palette.values['--ename-shade']);
        context.fillStyle = base;
        context.fillRect(0, 0, canvas.width, canvas.height);
        context.globalCompositeOperation = 'source-over';
        for (const placement of images) {
            const image = new Image();
            image.src = placement.source;
            await image.decode();
            context.imageSmoothingEnabled = placement.smooth;
            context.imageSmoothingQuality = 'high';
            context.drawImage(image, Math.round(placement.x), Math.round(placement.y),
                Math.round(placement.width), Math.round(placement.height));
        }
        context.restore();
        return canvas;
    }

    async function createCardPdf(faces) {
        const encoder = new TextEncoder();
        const chunks = [];
        const offsets = [0];
        let length = 0;
        function append(value) {
            const bytes = typeof value === 'string' ? encoder.encode(value) : value;
            chunks.push(bytes);
            length += bytes.byteLength;
        }
        function object(id, dictionary, stream) {
            offsets[id] = length;
            append(`${id} 0 obj\n${dictionary}`);
            if (stream) {
                append('\nstream\n');
                append(stream);
                append('\nendstream');
            }
            append('\nendobj\n');
        }
        const width = 252;
        const height = width * 272 / 476;
        append('%PDF-1.4\n');
        object(1, '<< /Type /Catalog /Pages 2 0 R >>');
        const kids = faces.map((_, index) => `${3 + index * 3} 0 R`).join(' ');
        object(2, `<< /Type /Pages /Kids [${kids}] /Count ${faces.length} >>`);
        for (const [index, face] of faces.entries()) {
            const id = 3 + index * 3;
            const { width: pixelsWide, height: pixelsHigh } = face;
            const rgba = face.getContext('2d').getImageData(0, 0, pixelsWide, pixelsHigh).data;
            const rgb = new Uint8Array(pixelsWide * pixelsHigh * 3);
            for (let pixel = 0; pixel < pixelsWide * pixelsHigh; pixel++) {
                const alpha = rgba[pixel * 4 + 3] / 255;
                for (let channel = 0; channel < 3; channel++) {
                    rgb[pixel * 3 + channel] = Math.round(rgba[pixel * 4 + channel] * alpha + 255 * (1 - alpha));
                }
            }
            const compressed = new Blob([rgb]).stream().pipeThrough(new CompressionStream('deflate'));
            const image = new Uint8Array(await new Response(compressed).arrayBuffer());
            const drawing = encoder.encode(`q ${width} 0 0 ${height} 0 0 cm /Card Do Q\n`);
            object(id, `<< /Type /Page /Parent 2 0 R /MediaBox [0 0 ${width} ${height}] /Resources << /XObject << /Card ${id + 1} 0 R >> >> /Contents ${id + 2} 0 R >>`);
            object(id + 1, `<< /Type /XObject /Subtype /Image /Width ${pixelsWide} /Height ${pixelsHigh} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length ${image.byteLength} >>`, image);
            object(id + 2, `<< /Length ${drawing.byteLength} >>`, drawing);
        }
        const startXref = length;
        append(`xref\n0 ${offsets.length}\n0000000000 65535 f \n`);
        for (const offset of offsets.slice(1)) append(`${String(offset).padStart(10, '0')} 00000 n \n`);
        append(`trailer\n<< /Size ${offsets.length} /Root 1 0 R >>\nstartxref\n${startXref}\n%%EOF\n`);
        return new Blob(chunks, { type: 'application/pdf' });
    }

    document.addEventListener('hrms:page-ready', attach);
    attach();
})();
