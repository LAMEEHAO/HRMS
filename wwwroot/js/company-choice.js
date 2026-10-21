(() => {
    'use strict';
    for (const image of document.querySelectorAll('[data-company-logo-image]')) {
        if (image.dataset.bound) continue;
        image.dataset.bound = 'true';
        const mark = image.closest('[data-company-logo]');
        const initials = mark?.querySelector('[data-company-initials]');
        if (!mark || !initials) continue;
        const show = () => {
            const loaded = image.naturalWidth > 0;
            image.hidden = !loaded;
            initials.hidden = loaded;
            mark.classList.toggle('has-image', loaded);
        };
        const fallback = () => { image.hidden = true; initials.hidden = false; mark.classList.remove('has-image'); };
        image.addEventListener('load', show);
        image.addEventListener('error', fallback);
        if (image.complete) show();
    }
})();
