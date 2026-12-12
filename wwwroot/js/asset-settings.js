(() => {
    const root = document.querySelector('[data-asset-settings]');
    if (!root || root.dataset.settingsReady) return;
    root.dataset.settingsReady = 'true';

    const search = root.querySelector('[data-category-search]');
    const clearSearch = root.querySelector('.settings-search [data-category-clear]');
    const count = root.querySelector('[data-category-count]');
    const empty = root.querySelector('[data-category-empty]');
    const table = root.querySelector('.settings-category-table');
    const rows = [...table.querySelectorAll('[data-category-row]')];
    const filters = [...root.querySelectorAll('[data-category-filter]')];
    let active = 'all';

    function update() {
        const query = search.value.trim().toLocaleLowerCase();
        let matches = 0;
        for (const row of rows) {
            row.hidden = (active !== 'all' && row.dataset.categoryRow !== active)
                || !row.dataset.categoryName.toLocaleLowerCase().includes(query);
            if (!row.hidden) matches++;
            else row.querySelector('.ar-menu:popover-open')?.hidePopover();
        }
        count.textContent = (matches === 1 ? count.dataset.one : count.dataset.many).replace('{0}', String(matches));
        clearSearch.hidden = search.value === '';
        empty.hidden = matches > 0;
        table.hidden = matches === 0;
        filters.forEach(button => button.setAttribute('aria-pressed', String(button.dataset.categoryFilter === active)));
    }

    search.addEventListener('input', update);
    root.addEventListener('click', event => {
        const filter = event.target.closest('[data-category-filter]');
        if (filter) {
            active = filter.dataset.categoryFilter;
            update();
        }
        const clear = event.target.closest('[data-category-clear]');
        if (clear) {
            search.value = '';
            if (clear.closest('[data-category-empty]')) active = 'all';
            update();
            search.focus();
        }
    });

    for (const button of root.querySelectorAll('[data-category-menu]')) {
        const menu = button.popoverTargetElement;
        if (!menu) continue;
        menu.addEventListener('beforetoggle', event => {
            if (event.newState !== 'open') return;
            const anchor = button.getBoundingClientRect();
            const below = innerHeight - anchor.bottom - 16;
            const above = anchor.top - 16;
            const opensUp = below < 112 && above > below;
            menu.dataset.placement = opensUp ? 'above' : 'below';
            menu.style.right = Math.max(8, innerWidth - Math.max(anchor.right, 208)) + 'px';
            menu.style.top = opensUp ? '' : (anchor.bottom + 8) + 'px';
            menu.style.bottom = opensUp ? (innerHeight - anchor.top + 8) + 'px' : '';
            menu.style.maxHeight = Math.max(0, opensUp ? above : below) + 'px';
        });
    }

    const lifetime = new AbortController();
    window.hrmsReturn?.registerFilters(root, "assetCategories",
        () => ({ query: search.value, active }),
        saved => {
            search.value = saved.query;
            active = saved.active;
            update();
        });
    window.addEventListener('scroll', event => {
        const menu = root.querySelector('.ar-menu:popover-open');
        if (menu && (!(event.target instanceof Node) || !menu.contains(event.target))) menu.hidePopover();
    }, { capture: true, passive: true, signal: lifetime.signal });
    window.addEventListener('resize', () => root.querySelector('.ar-menu:popover-open')?.hidePopover(), { signal: lifetime.signal });
    document.addEventListener('hrms:page-ready', () => {
        if (!root.isConnected) lifetime.abort();
    }, { signal: lifetime.signal });
})();
