(() => {
    if (window.hrmsProfileOverviewReady) return;
    window.hrmsProfileOverviewReady = true;

    let profile;
    const formValues = form => new URLSearchParams(new FormData(form)).toString();

    function openCompletionTarget(scroll = false) {
        const target = profile?.querySelector(':is(#profile-edit-personal, #profile-edit-contact, #profile-add-contact, #profile-photo):target');
        if (!target) return;
        if (target.matches('details')) target.open = true;
        if (scroll) {
            target.scrollIntoView({ block: 'nearest' });
            target.querySelector('summary')?.focus({ preventScroll: true });
        }
    }

    function attach() {
        const root = document.querySelector('[data-profile-overview]');
        if (root === profile) return;
        profile = root;
        if (!root) return;

        const originals = new WeakMap();
        for (const form of root.querySelectorAll('[data-profile-form]')) {
            originals.set(form, formValues(form));
            if (form.dataset.invalid) markDirty(form, true);
        }

        function markDirty(form, dirty) {
            form.toggleAttribute('data-profile-dirty', dirty);
            form.querySelector('[data-profile-unsaved]').hidden = !dirty;
        }

        function update(event) {
            const form = event.target.closest('[data-profile-form]');
            if (form) markDirty(form, Boolean(form.dataset.invalid) || formValues(form) !== originals.get(form));
        }

        function cancelEditor(editor) {
            const form = editor.querySelector('[data-profile-form]');
            if (form.dataset.invalid) {
                form.removeAttribute('data-profile-dirty');
                const url = new URL(location.href);
                url.searchParams.delete('handler');
                url.hash = '';
                location.replace(url.href);
                return;
            }
            form.reset();
            markDirty(form, false);
            editor.open = false;
            editor.querySelector('summary').focus({ preventScroll: true });
        }

        root.addEventListener('input', update);
        root.addEventListener('change', update);
        root.addEventListener('submit', event => {
            const otherDraft = [...root.querySelectorAll('[data-profile-dirty]')]
                .some(form => form !== event.target);
            if (otherDraft && !window.confirm(root.dataset.discardMessage)) {
                event.preventDefault();
                return;
            }
            const text = event.target.dataset.profileConfirm;
            if (text && !window.confirm(text)) event.preventDefault();
        });

        root.addEventListener('click', async event => {
            const copy = event.target.closest('[data-profile-copy]');
            if (copy) {
                try {
                    await navigator.clipboard.writeText(copy.dataset.profileCopy);
                    window.hrmsToast?.show({ message: root.dataset.copiedMessage, type: 'success' });
                } catch {
                    window.hrmsToast?.show({ message: root.dataset.copyError, type: 'error' });
                }
                return;
            }
            const cancel = event.target.closest('[data-profile-cancel]');
            if (cancel) {
                cancelEditor(cancel.closest('details'));
                return;
            }
            const editor = event.target.closest(':is(.profile-section-editor, .profile-contact-editor) > summary')?.parentElement;
            if (editor?.open && editor.querySelector('[data-profile-dirty]')) {
                event.preventDefault();
                if (window.confirm(root.dataset.discardMessage)) cancelEditor(editor);
                return;
            }
            const complete = event.target.closest('[data-profile-complete]');
            if (complete?.getAttribute('href') === '#profile-photo' && !event.metaKey && !event.ctrlKey && !event.shiftKey && !event.altKey) {
                const button = root.querySelector('#profile-photo [data-picture-open]:enabled');
                if (button) {
                    event.preventDefault();
                    button.click();
                }
            }
        });

        root.addEventListener('hrms:picture-saved', () => {
            const strip = root.querySelector('[data-profile-completion]');
            const photoTask = strip?.querySelector('[data-target="#profile-photo"]');
            if (!photoTask) return;
            photoTask.remove();
            const missing = strip.querySelectorAll('[data-completion-item]');
            const total = Number(strip.dataset.checks);
            const completion = Math.round(100 * (total - missing.length) / total);
            strip.querySelector('progress').value = completion;
            strip.querySelector('[data-profile-progress-label]').textContent = root.dataset.completionMessage.replace('{0}', completion);
            const link = strip.querySelector('[data-profile-complete]');
            if (!missing.length) {
                const camera = root.querySelector('#profile-photo [data-picture-open]');
                if (strip.contains(document.activeElement)) camera?.focus();
                strip.querySelector('[data-profile-checklist]').hidden = true;
                link.hidden = true;
                return;
            }
            link.href = missing[0].dataset.target;
        });

        openCompletionTarget(Boolean(location.hash));
    }

    document.addEventListener('hrms:before-navigate', event => {
        if (profile?.querySelector('[data-profile-dirty]') && !window.confirm(profile.dataset.discardMessage)) event.preventDefault();
    });
    window.addEventListener('beforeunload', event => {
        if (!profile?.querySelector('[data-profile-dirty]')) return;
        event.preventDefault();
        event.returnValue = '';
    });
    window.addEventListener('hashchange', () => openCompletionTarget(true));
    document.addEventListener('hrms:page-ready', () => {
        attach();
        openCompletionTarget(true);
    });
    attach();
})();
