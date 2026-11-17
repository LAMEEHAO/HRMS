(() => {
    'use strict';
    if (window.hrmsProfileSettings) { window.hrmsProfileSettings.attach(); return; }
    let current = null;
    function attach() {
        const root = document.querySelector('[data-profile-settings]');
        if (!root) { current = null; return; }
        if (current?.root === root) return;
        const forms = [...root.querySelectorAll('form[data-settings-save]')];
        const initial = new Map(); let submitted = null;
        for (const form of forms) {
            const fields = [...form.querySelectorAll('input:not([type="hidden"])')];
            initial.set(form, fields.map(field => ({ field, value: field.name === 'displayName' ? form.dataset.initialName || '' : field.defaultValue || '' })));
            form.addEventListener('input', () => { submitted = null; });
            form.addEventListener('submit', event => {
                if (!root.isConnected) return;
                const otherDirty = forms.some(other => other !== form && dirty(other));
                if (otherDirty && !window.confirm(t('Saving this section will discard unsaved changes in the other section. Continue?'))) { event.preventDefault(); return; }
                submitted = otherDirty ? 'all' : form;
            });
        }
        function dirty(form) { return initial.get(form).some(({ field, value }) => field.value !== value); }
        current = { root, dirty: () => root.isConnected && forms.some(form => submitted !== 'all' && submitted !== form && dirty(form)) };
    }
    window.addEventListener('beforeunload', event => {
        if (current?.dirty()) { event.preventDefault(); event.returnValue = ''; }
    });
    document.addEventListener('hrms:before-navigate', event => {
        if (current?.dirty() && !window.confirm(t('You have unsaved profile settings. Leave without saving?'))) event.preventDefault();
    });
    document.addEventListener('hrms:page-ready', attach);
    window.hrmsProfileSettings = { attach }; attach();
})();
