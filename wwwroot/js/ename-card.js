/**
 * Digital E-Name Card & vCard Exporter
 * HQHRMS - Executive Digital Business Card
 */
(function () {
    const translate = key => typeof window.t === 'function' ? window.t(key) : key;

    class CardLogoError extends Error {}

    let currentFlipped = true; // Default to Contact side (back)

    window.openEnameCardModal = function () {
        const modal = document.getElementById('enameCardModal');
        if (!modal) return;

        modal.classList.remove('lms-hidden');
        document.body.classList.add('ename-modal-open');

        // Set default to Contact side (Back)
        const flipper = document.getElementById('enameCardFlipper');
        if (flipper) {
            currentFlipped = true;
            flipper.classList.add('is-flipped');
            updateFlipButtonText();
        }

        // Accessibility focus
        const closeBtn = modal.querySelector('.ename-modal-close');
        if (closeBtn) closeBtn.focus();
    };

    window.closeEnameCardModal = function () {
        const modal = document.getElementById('enameCardModal');
        if (!modal) return;
        modal.classList.add('lms-hidden');
        document.body.classList.remove('ename-modal-open');
    };

    window.toggleCardFlip = function () {
        const flipper = document.getElementById('enameCardFlipper');
        if (!flipper) return;
        currentFlipped = !currentFlipped;
        flipper.classList.toggle('is-flipped', currentFlipped);
        updateFlipButtonText();
    };

    function updateFlipButtonText() {
        const downloadButton = document.getElementById('enameDownloadSide');
        if (downloadButton) {
            downloadButton.textContent = currentFlipped ? translate('Download Back') : translate('Download Front');
        }
        const btnText = document.getElementById('flipBtnText');
        if (btnText) {
            btnText.textContent = currentFlipped ? translate('Flip to Brand Side') : translate('Flip to Contact Side');
        }
    }

    window.downloadVCardFile = function () {
        const flipper = document.getElementById('enameCardFlipper');
        const vcardData = flipper ? flipper.getAttribute('data-vcard') : null;
        if (!vcardData) return;

        const empName = (document.getElementById('enameEmpName')?.textContent || 'contact').trim().replace(/[^a-zA-Z0-9_-]/g, '_');
        const blob = new Blob([vcardData], { type: 'text/vcard;charset=utf-8;' });
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = `${empName}.vcf`;
        document.body.appendChild(a);
        a.click();
        document.body.removeChild(a);
        URL.revokeObjectURL(url);
    };

    window.downloadEnameCardImage = async function (button, both = false) {
        const modal = button.closest('#enameCardModal');
        const flipper = modal.querySelector('#enameCardFlipper');
        if (!flipper || button.disabled) return;

        const isJpeg = modal.querySelector('#enameExportFormat').value === 'jpeg';
        const extension = isJpeg ? 'jpg' : 'png';
        const sides = both ? ['Front', 'Back'] : [currentFlipped ? 'Back' : 'Front'];
        const staffName = modal.querySelector('#enameEmpName')?.textContent
            .trim().replace(/[^\p{L}\p{M}\p{N}_-]+/gu, '_').replace(/^_+|_+$/g, '') || 'Staff';
        const controls = modal.querySelectorAll('[data-ename-export]');
        const error = modal.querySelector('.ename-export-error');
        controls.forEach(control => { control.disabled = true; });
        error.hidden = true;
        try {
            await document.fonts.ready;
            const logoSource = sides
                .map(side => flipper.querySelector('.ename-card-face-' + side.toLowerCase() + ' [data-export-logo]'))
                .find(Boolean);
            const logo = await loadExportLogo(logoSource);
            const faces = [];
            for (const side of sides) {
                const face = flipper.querySelector('.ename-card-face-' + side.toLowerCase());
                faces.push(await renderCardImage(face, isJpeg, logo));
            }

            const canvas = both ? stackCardFaces(faces[0], faces[1]) : faces[0];
            const mimeType = isJpeg ? 'image/jpeg' : 'image/png';
            const blob = await new Promise(resolve => canvas.toBlob(resolve, mimeType, isJpeg ? 0.95 : undefined));
            if (!blob || blob.type !== mimeType) throw new Error('Business card export failed');

            const url = URL.createObjectURL(blob);
            const link = document.createElement('a');
            link.href = url;
            link.download = `${staffName}_NameCard_${both ? 'Both' : sides[0]}.${extension}`;
            document.body.appendChild(link);
            link.click();
            link.remove();
            setTimeout(() => URL.revokeObjectURL(url), 1000);
        } catch (failure) {
            error.textContent = failure instanceof CardLogoError
                ? translate('The company logo could not be loaded. Check its image in Company setup and try again.') : translate('Could not download the business card. Please try again.');
            error.hidden = false;
        } finally {
            controls.forEach(control => { control.disabled = false; });
        }
    };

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

    async function renderCardImage(face, isJpeg, logo) {
        const scale = 3;
        let logoPlacement;
        const canvas = await window.html2canvas(face, {
            scale,
            backgroundColor: isJpeg ? '#ffffff' : null,
            useCORS: true,
            logging: false,
            async onclone(clone, clonedFace) {
                const clonedFlipper = clone.getElementById('enameCardFlipper');
                // The live flipper animates for 650 ms. Remove the animation in the
                // clone before measuring so the logo cannot be mirrored or measured edge-on.
                for (const element of [clonedFlipper.closest('.ename-card-scene'), clonedFlipper, clonedFace]) {
                    if (!element) continue;
                    element.style.setProperty('transition', 'none', 'important');
                    element.style.setProperty('transform', 'none', 'important');
                    element.style.setProperty('perspective', 'none', 'important');
                }
                clonedFace.style.backfaceVisibility = 'visible';

                const logoImage = clonedFace.querySelector('[data-export-logo]');
                if (logoImage && logo) {
                    logoImage.onerror = null;
                    logoImage.removeAttribute('srcset');
                    logoImage.src = logo;
                    await logoImage.decode();
                    logoImage.style.setProperty('display', 'block', 'important');
                    logoImage.nextElementSibling?.style.setProperty('display', 'none');

                    // Position the raster logo inside the reserved brand box.
                    // Replaced image bounds in the clone can differ from the captured layout.
                    const cardBounds = clonedFace.getBoundingClientRect();
                    const box = logoImage.parentElement.getBoundingClientRect();
                    if (!(cardBounds.width > 0 && cardBounds.height > 0
                        && box.width > 0 && box.height > 0)) {
                        throw new CardLogoError();
                    }
                    const fit = Math.min(box.width / logoImage.naturalWidth, box.height / logoImage.naturalHeight);
                    const width = logoImage.naturalWidth * fit;
                    const height = logoImage.naturalHeight * fit;
                    const centered = clonedFace.classList.contains('ename-card-face-back');
                    logoPlacement = {
                        x: (box.left - cardBounds.left + (centered ? (box.width - width) / 2 : 0)) / cardBounds.width,
                        y: (box.top - cardBounds.top + (box.height - height) / 2) / cardBounds.height,
                        width: width / cardBounds.width,
                        height: height / cardBounds.height
                    };
                    logoImage.style.visibility = 'hidden';
                }
                const qrImage = clonedFace.querySelector('.ename-qr-img');
                if (qrImage && qrImage.src) {
                    try { await qrImage.decode(); } catch { /* already decoded or fallback */ }
                }
                for (const icon of clonedFace.querySelectorAll('svg[stroke="currentColor"]')) {
                    icon.setAttribute('stroke', clone.defaultView.getComputedStyle(icon).color);
                }

                // SVGs are rendered as standalone images and need their theme colours inlined.
                for (const element of clonedFace.querySelectorAll('svg [fill], svg [stop-color]')) {
                    for (const attribute of ['fill', 'stop-color']) {
                        const value = element.getAttribute(attribute);
                        if (value?.startsWith('var(')) {
                            const colour = clone.defaultView.getComputedStyle(element)
                                .getPropertyValue(value.slice(4, -1)).trim();
                            if (colour) element.setAttribute(attribute, colour);
                        }
                    }
                }
            }
        });
        if (logoPlacement) {
            const image = new Image();
            image.src = logo;
            await image.decode();
            const { x, y, width, height } = logoPlacement;
            const context = canvas.getContext('2d');
            // html2canvas leaves a scaled and translated drawing context.
            // The placement above is already expressed in output pixels.
            context.save();
            context.resetTransform();
            context.drawImage(image, x * canvas.width, y * canvas.height, width * canvas.width, height * canvas.height);
            context.restore();
        }
        return canvas;
    }

    window.printEnameCard = function () {
        window.print();
    };

    // Keyboard support: ESC to close modal
    document.addEventListener('keydown', function (e) {
        const modal = document.getElementById('enameCardModal');
        if (!modal || modal.classList.contains('lms-hidden')) return;

        if (e.key === 'Escape') {
            closeEnameCardModal();
        }
    });
})();
