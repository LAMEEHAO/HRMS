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
