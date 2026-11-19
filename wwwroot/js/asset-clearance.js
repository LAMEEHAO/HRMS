document.querySelectorAll('form[data-clearance-confirm]').forEach(form => {
    form.addEventListener('submit', event => {
        if (!window.confirm(form.dataset.clearanceConfirm)) event.preventDefault();
    });
});
document.querySelectorAll('.clearance-item-form').forEach(form => {
    form.addEventListener('submit', event => {
        const action = form.querySelector('select[name="action"]')?.value;
        if (action === 'waive' && !window.confirm(t('Approve this missing-item exception? The asset has not been returned. No payroll deduction will be made.'))) event.preventDefault();
        if (action === 'resolve' && !window.confirm(t('Acknowledge the damaged return and its recorded resolution? No payroll deduction will be made.'))) event.preventDefault();
    });
});
