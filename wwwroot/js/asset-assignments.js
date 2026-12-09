(() => {
    const root = document.querySelector('[data-asset-assignments], [data-asset-maintenance]');
    if (!root || root.dataset.arReady) return;
    root.dataset.arReady = 'true';

    const form = root.querySelector('.ar-filter-form');
    const search = form.elements.namedItem('Search');
    const clearSearch = root.querySelector('[data-register-clear-search]');
    const syncSearch = () => { clearSearch.hidden = !search.value; };
    syncSearch();
    search.addEventListener('input', syncSearch);
    clearSearch.addEventListener('click', () => {
        search.value = '';
        syncSearch();
        search.focus();
        form.requestSubmit();
    });
    for (const control of form.elements) {
        if (control instanceof HTMLSelectElement) {
            control.addEventListener('change', () => form.requestSubmit());
        }
    }

    for (const image of root.querySelectorAll('.assignment-avatar img')) {
        image.addEventListener('error', () => { image.hidden = true; });
        if (image.complete && image.naturalWidth === 0) image.hidden = true;
    }

    const footer = root.querySelector('.ar-footer');
    function positionMenu(button, menu, itemCount) {
        const gap = 8;
        const rect = button.getBoundingClientRect();
        const below = Math.min(innerHeight, footer.getBoundingClientRect().top) - rect.bottom - gap * 2;
        const above = rect.top - gap * 2;
        const opensUp = below < itemCount * 36 + 14 && above > below;
        menu.dataset.placement = opensUp ? 'above' : 'below';
        menu.style.right = Math.max(gap, innerWidth - Math.max(rect.right, 200 + gap)) + 'px';
        menu.style.top = opensUp ? '' : rect.bottom + gap + 'px';
        menu.style.bottom = opensUp ? innerHeight - rect.top + gap + 'px' : '';
        menu.style.maxHeight = Math.max(0, opensUp ? above : below) + 'px';
    }

    for (const button of root.querySelectorAll('[data-register-menu]')) {
        const menu = button.popoverTargetElement;
        const links = [...menu.querySelectorAll('a')];
        menu.addEventListener('beforetoggle', event => {
            if (event.newState === 'open') positionMenu(button, menu, links.length);
        });
        button.addEventListener('keydown', event => {
            if (event.key !== 'ArrowDown' && event.key !== 'ArrowUp') return;
            event.preventDefault();
            if (!menu.matches(':popover-open')) menu.showPopover();
            (event.key === 'ArrowDown' ? links[0] : links.at(-1)).focus();
        });
        menu.addEventListener('keydown', event => {
            if (event.key === 'Escape') {
                event.preventDefault();
                menu.hidePopover();
                button.focus();
                return;
            }
            if (!['ArrowDown', 'ArrowUp', 'Home', 'End'].includes(event.key)) return;
            event.preventDefault();
            const index = links.indexOf(document.activeElement);
            const step = event.key === 'ArrowDown' ? 1 : -1;
            const next = event.key === 'Home' ? 0 : event.key === 'End' ? links.length - 1
                : (index + step + links.length) % links.length;
            links[next].focus();
        });
    }
    const lifetime = new AbortController();
    const keepMenuVisible = event => {
        const menu = root.querySelector('.ar-menu:popover-open');
        if (!menu || (event.target instanceof Node && menu.contains(event.target))) return;
        const button = menu.previousElementSibling;
        const rect = button.getBoundingClientRect();
        if (rect.bottom < 0 || rect.top > innerHeight) menu.hidePopover();
        else positionMenu(button, menu, menu.querySelectorAll('a').length);
    };
    window.addEventListener('scroll', keepMenuVisible, { capture: true, passive: true, signal: lifetime.signal });
    window.addEventListener('resize', keepMenuVisible, { signal: lifetime.signal });
    document.addEventListener('hrms:page-ready', () => {
        if (!root.isConnected) lifetime.abort();
    }, { signal: lifetime.signal });
})();
