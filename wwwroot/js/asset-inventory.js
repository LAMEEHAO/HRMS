(() => {
    const root = document.querySelector('[data-asset-inventory]');
    if (!root || root.dataset.arReady) return;
    root.dataset.arReady = 'true';

    const form = root.querySelector('#asset-register-filters');
    const search = form.elements.namedItem('Search');
    const clearSearch = root.querySelector('[data-ar-clear-search]');
    const rows = [...root.querySelectorAll('[data-ar-row]')];
    const selectAll = root.querySelector('[data-ar-select-all]');
    const bulk = root.querySelector('[data-ar-bulk]');
    const statusDialog = root.querySelector('[data-ar-status-dialog]');
    const statusButton = root.querySelector('[data-ar-status-open]');
    const feedback = root.querySelector('[data-ar-feedback]');
    let feedbackTimer;
    const selectedRows = () => rows.filter(row => row.querySelector('[data-ar-select]')?.checked);
    const syncSearch = () => { clearSearch.hidden = !search.value; };

    syncSearch();
    search.addEventListener('input', syncSearch);
    search.addEventListener('search', () => {
        if (!search.value && search.defaultValue) form.requestSubmit();
    });
    clearSearch.addEventListener('click', () => {
        search.value = '';
        syncSearch();
        form.requestSubmit();
    });
    form.addEventListener('submit', syncSearch);
    for (const select of form.elements) {
        if (select instanceof HTMLSelectElement) select.addEventListener('change', () => form.requestSubmit());
    }

    root.querySelectorAll('[data-ar-export], [data-ar-select-all], [data-ar-select], .ar-more, [data-ar-copy]')
        .forEach(control => { control.hidden = false; });

    function updateSelection() {
        const selection = selectedRows();
        if (!bulk) return;
        bulk.hidden = selection.length === 0;
        selectAll.checked = selection.length === rows.length;
        selectAll.indeterminate = selection.length > 0 && !selectAll.checked;
        const count = bulk.querySelector('[data-ar-selected]');
        count.textContent = count.dataset.selectedLabel.replace('{0}', String(selection.length));
        if (statusButton) statusButton.disabled = !selection.some(row => row.querySelector('[data-ar-status-action]'));
    }

    selectAll?.addEventListener('change', () => {
        for (const row of rows) row.querySelector('[data-ar-select]').checked = selectAll.checked;
        updateSelection();
    });
    root.querySelector('[data-ar-clear-selection]')?.addEventListener('click', () => {
        for (const row of rows) row.querySelector('[data-ar-select]').checked = false;
        updateSelection();
        if (selectAll.getClientRects().length) selectAll.focus();
        else rows[0]?.querySelector('[data-ar-select]')?.focus();
    });

    function exportRows(selection) {
        const headers = ['Code', 'Asset', 'Category', 'Site', 'Serial number', 'Warranty end', 'Assigned employee', 'Status'];
        const fields = ['code', 'name', 'category', 'site', 'serial', 'warranty', 'employee', 'status'];
        const cell = (value = '') => {
            // Treat spreadsheet formula prefixes as text, including after whitespace.
            const safe = /^[\s\uFEFF]*[=+\-@]|^[\t\r\n]/.test(value) ? "'" + value : value;
            return '"' + safe.replaceAll('"', '""') + '"';
        };
        const contents = [headers, ...selection.map(row => fields.map(field => row.dataset[field]))]
            .map(row => row.map(cell).join(',')).join('\r\n');
        const url = URL.createObjectURL(new Blob(['\uFEFF', contents], { type: 'text/csv;charset=utf-8' }));
        const link = document.createElement('a');
        link.href = url;
        link.download = 'asset-register.csv';
        link.click();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    }
    root.querySelector('[data-ar-export]')?.addEventListener('click', () => exportRows(rows));
    root.querySelector('[data-ar-export-selected]')?.addEventListener('click', () => exportRows(selectedRows()));

    statusButton?.addEventListener('click', () => {
        const list = statusDialog.querySelector('[data-ar-status-list]');
        list.replaceChildren(...selectedRows().flatMap(row => {
            const action = row.querySelector('[data-ar-status-action]');
            if (!action) return [];
            const item = document.createElement('li');
            const link = document.createElement('a');
            link.href = action.href;
            link.textContent = row.dataset.name + ' · ' + row.dataset.code;
            item.append(link);
            return [item];
        }));
        statusDialog.showModal();
    });

    for (const row of rows) {
        row.querySelector('[data-ar-select]')?.addEventListener('change', updateSelection);
        row.addEventListener('click', event => {
            if (event.defaultPrevented || event.button !== 0 || event.target.closest('a, button, input, [popover]')
                || window.getSelection()?.toString()) return;
            row.querySelector('[data-ar-view]').click();
        });
        const copy = row.querySelector('[data-ar-copy]');
        let copyTimer;
        copy.addEventListener('click', async () => {
            try {
                await navigator.clipboard.writeText(row.dataset.code);
                copy.dataset.copied = 'true';
                clearTimeout(copyTimer);
                copyTimer = setTimeout(() => { delete copy.dataset.copied; }, 1400);
                announceCopy('success', feedback.dataset.copied);
            } catch {
                announceCopy('error', feedback.dataset.copyFailed);
            }
        });
        const more = row.querySelector('.ar-more');
        const menu = row.querySelector('.ar-menu');
        const items = [...menu.querySelectorAll('a')];
        menu.addEventListener('beforetoggle', event => {
            if (event.newState !== 'open') return;
            // Native popovers render in the browser top layer, outside the table's clipping.
            const gap = 8;
            const rect = more.getBoundingClientRect();
            const footerTop = root.querySelector('.ar-footer').getBoundingClientRect().top;
            const below = Math.min(innerHeight - gap, footerTop - gap) - rect.bottom - gap;
            const above = rect.top - gap * 2;
            const opensUp = below < 200;
            menu.dataset.placement = opensUp ? 'above' : 'below';
            menu.style.right = Math.max(gap, innerWidth - Math.max(rect.right, 200 + gap)) + 'px';
            menu.style.top = opensUp ? '' : rect.bottom + gap + 'px';
            menu.style.bottom = opensUp ? innerHeight - rect.top + gap + 'px' : '';
            menu.style.maxHeight = Math.max(0, opensUp ? above : below) + 'px';
        });
        more.addEventListener('keydown', event => {
            if (event.key !== 'ArrowDown' && event.key !== 'ArrowUp') return;
            event.preventDefault();
            if (!menu.matches(':popover-open')) menu.showPopover();
            (event.key === 'ArrowDown' ? items[0] : items.at(-1))?.focus();
        });
        menu.addEventListener('keydown', event => {
            if (event.key === 'Escape') {
                event.preventDefault();
                menu.hidePopover();
                more.focus();
                return;
            }
            if (!['ArrowDown', 'ArrowUp', 'Home', 'End'].includes(event.key)) return;
            event.preventDefault();
            const index = items.indexOf(document.activeElement);
            const next = event.key === 'Home' ? 0 : event.key === 'End' ? items.length - 1
                : (index + (event.key === 'ArrowDown' ? 1 : -1) + items.length) % items.length;
            items[next]?.focus();
        });
    }

    function announceCopy(type, message) {
        if (window.hrmsToast) {
            window.hrmsToast.show({ type, message });
            return;
        }
        clearTimeout(feedbackTimer);
        feedback.textContent = message;
        feedbackTimer = setTimeout(() => { feedback.textContent = ''; }, 1400);
    }

    window.addEventListener('scroll', event => {
        const menu = root.querySelector('.ar-menu:popover-open');
        if (menu && (!(event.target instanceof Node) || !menu.contains(event.target))) menu.hidePopover();
    }, { passive: true, capture: true, signal: cleanupSignal() });

    function cleanupSignal() {
        const controller = new AbortController();
        document.addEventListener('hrms:page-ready', () => {
            if (!root.isConnected) controller.abort();
        }, { signal: controller.signal });
        return controller.signal;
    }
})();
