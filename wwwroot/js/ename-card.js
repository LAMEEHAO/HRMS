/**
 * Digital E-Name Card & vCard Exporter
 * HQHRMS - Executive Digital Business Card
 */
(function () {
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
            downloadButton.textContent = currentFlipped ? t('Download Back') : t('Download Front');
        }
        const btnText = document.getElementById('flipBtnText');
        if (btnText) {
            btnText.textContent = currentFlipped ? t('Flip to Brand Side') : t('Flip to Contact Side');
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
            const logo = await loadExportLogo(flipper.querySelector('[data-export-logo]'));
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
        } catch {
            error.textContent = t('Could not download the business card. Please try again.');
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
        for (const url of new Set([source.currentSrc || source.src, source.dataset.exportLogo])) {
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
        throw new Error('Company logo unavailable');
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
                clonedFlipper.style.transform = 'none';
                clonedFace.style.transform = 'none';
                clonedFace.style.backfaceVisibility = 'visible';

                const logoImage = clonedFace.querySelector('[data-export-logo]');
                if (logoImage && logo) {
                    logoImage.onerror = null;
                    logoImage.removeAttribute('srcset');
                    logoImage.src = logo;
                    await logoImage.decode();
                    logoImage.style.removeProperty('display');
                    logoImage.nextElementSibling?.style.setProperty('display', 'none');

                    // Composite the logo explicitly after html2canvas renders the card.
                    const cardBounds = clonedFace.getBoundingClientRect();
                    const logoBounds = logoImage.getBoundingClientRect();
                    logoPlacement = {
                        x: logoBounds.left - cardBounds.left,
                        y: logoBounds.top - cardBounds.top,
                        width: logoBounds.width,
                        height: logoBounds.height
                    };
                    logoImage.style.visibility = 'hidden';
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
            canvas.getContext('2d').drawImage(image, x * scale, y * scale, width * scale, height * scale);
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
