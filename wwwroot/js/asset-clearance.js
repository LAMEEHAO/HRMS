(() => {
    const page = document.querySelector('.clearance-page');
    if (!page || page.dataset.clearanceConfirmReady) return;
    page.dataset.clearanceConfirmReady = 'true';
    page.addEventListener('submit', event => {
        const form = event.target;
        const decision = form.dataset.clearanceConfirm;
        if (decision && !window.confirm(decision)) event.preventDefault();
        if (!form.matches('.clearance-item-form')) return;
        const action = form.querySelector('select[name="action"]')?.value;
        if (action === 'waive' && !window.confirm(t('Approve this missing-item exception? The asset has not been returned. No payroll deduction will be made.'))) event.preventDefault();
        if (action === 'resolve' && !window.confirm(t('Acknowledge the damaged return and its recorded resolution? No payroll deduction will be made.'))) event.preventDefault();
    }, true);
})();

(() => {
    const root = document.querySelector('[data-clearance-register]');
    if (!root || root.dataset.arReady) return;
    root.dataset.arReady = 'true';

    const form = root.querySelector('#clearance-filters');
    const search = form.elements.namedItem('Search');
    const clear = form.querySelector('[data-clearance-search-clear]');
    const syncClear = () => { clear.hidden = !search.value; };
    syncClear();
    search.addEventListener('input', syncClear);
    clear.addEventListener('click', () => {
        search.value = '';
        syncClear();
        form.requestSubmit();
    });
    for (const control of form.elements) {
        if (control instanceof HTMLSelectElement) control.addEventListener('change', () => form.requestSubmit());
    }

    for (const image of root.querySelectorAll('.clearance-avatar img')) {
        image.addEventListener('error', () => { image.hidden = true; });
        if (image.complete && image.naturalWidth === 0) image.hidden = true;
    }

    root.addEventListener('click', event => {
        if (event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.altKey || event.shiftKey
            || event.target.closest('a, button') || window.getSelection()?.toString()) return;
        event.target.closest('[data-clearance-row]')?.querySelector('[data-clearance-review]')?.click();
    });
})();
