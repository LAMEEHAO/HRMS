(() => {
    if (window.hrmsFeedback) { window.hrmsFeedback.attach(); return; }
    let current = null;
    function attach() {
    const root = document.querySelector('.feedback-page');
    if (!root) { current = null; return; }
    if (root.dataset.feedbackAttached) return;
    root.dataset.feedbackAttached = 'true';
    root.classList.add('feedback-enhanced');
    const returnFocus = new WeakMap();
    const autoCreate = root.querySelector('[data-feedback-auto="true"]');
    if (autoCreate) requestAnimationFrame(() => autoCreate.click());
    root.querySelectorAll('[data-feedback-open]').forEach(button => button.addEventListener('click', () => {
        const dialog = document.getElementById(button.dataset.feedbackOpen);
        if (!dialog || dialog.open) return;
        returnFocus.set(dialog, button);
        dialog.showModal();
    }));
    root.querySelectorAll('dialog').forEach(dialog => {
        dialog.querySelectorAll('[data-feedback-close]').forEach(button => button.addEventListener('click', () => dialog.close()));
        dialog.addEventListener('close', () => returnFocus.get(dialog)?.focus({ preventScroll: true }));
        // Outside clicks never close a dialog containing entered text.
    });
    root.querySelectorAll('[data-feedback-filter]').forEach(select => select.addEventListener('change', () => select.form.requestSubmit()));
    const wizard = root.querySelector('[data-feedback-wizard]');
    if (wizard) {
        const steps = [...wizard.querySelectorAll('[data-feedback-step]')];
        const markers = [...wizard.querySelectorAll('.feedback-steps li')];
        const previous = wizard.querySelector('[data-feedback-prev]');
        const next = wizard.querySelector('[data-feedback-next]');
        const submit = wizard.querySelector('[data-feedback-create-submit]');
        const error = wizard.querySelector('[data-feedback-wizard-error]');
        let step = 0;
        const standalone = wizard.querySelector('input[type="checkbox"][name="Input.Standalone"]');
        const cycle = wizard.elements['Input.Cycle'];
        const updateParticipants = () => {
            if (!standalone || !cycle) return;
            let eligible = 0;
            wizard.querySelectorAll('input[name="Input.Employees"]').forEach(input => {
                const member = (input.dataset.feedbackCycles || '').split(',').includes(cycle.value);
                input.disabled = !standalone.checked && !member;
                if (input.disabled) input.checked = false;
                input.closest('label').hidden = input.disabled;
                if (!input.disabled) eligible++;
            });
            const help = wizard.querySelector('[data-feedback-participant-help]');
            if (help) help.textContent = standalone.checked ? t('Standalone feedback: choose any eligible company employee. An official appraisal is not required.') : t('{0} eligible appraisal participants. Enable standalone feedback to include other employees.', eligible);
        };
        standalone?.addEventListener('change', updateParticipants);
        cycle?.addEventListener('change', updateParticipants);
        updateParticipants();
        const selected = name => [...wizard.querySelectorAll(`input[name="Input.${name}"]:checked`)];
        const show = () => {
            steps.forEach((element, index) => element.hidden = index !== step);
            markers.forEach((element, index) => index === step ? element.setAttribute('aria-current', 'step') : element.removeAttribute('aria-current'));
            previous.hidden = step === 0; next.hidden = step === steps.length - 1; submit.hidden = step !== steps.length - 1;
            if (step === 3) {
                const summary = wizard.querySelector('[data-feedback-summary]');
                summary.replaceChildren();
                const employees = selected('Employees'); const reviewers = selected('Reviewers');
                const pairs = employees.reduce((count, employee) => count + reviewers.filter(reviewer => reviewer.value !== employee.value).length, 0);
                for (const [label, value] of [[t('Round'), wizard.elements['Input.Name'].value], [t('Reviewees'), employees.length], [t('Reviewers'), reviewers.length], [t('Assignments'), pairs], [t('Deadline'), wizard.elements['Input.Due'].value], [t('Questions'), wizard.elements['Input.Questions'].value.split('\n').filter(s => s.trim()).length]]) {
                    const name = document.createElement('span'); name.textContent = label;
                    const content = document.createElement('strong'); content.textContent = String(value);
                    summary.append(name, content);
                }
            }
            error.textContent = '';
        };
        const kind = wizard.elements['Input.Kind']; const perspective = wizard.elements['Input.Perspective'];
        kind.addEventListener('change', () => {
            for (const option of perspective.options) option.disabled = kind.value === 'PEER' && option.value !== 'PEER';
            if (kind.value === 'PEER') perspective.value = 'PEER';
        });
        next.addEventListener('click', () => {
            const invalid = [...steps[step].querySelectorAll('input,select,textarea')].find(control => !control.checkValidity());
            if (invalid) { invalid.reportValidity(); return; }
            if (step === 1 && !selected('Employees').length) { error.textContent = t('Choose at least one employee receiving feedback.'); return; }
            if (step === 2 && (!selected('Reviewers').length || selected('Employees').some(employee => !selected('Reviewers').some(reviewer => reviewer.value !== employee.value)))) { error.textContent = t('Each reviewee needs at least one different reviewer.'); return; }
            step = Math.min(steps.length - 1, step + 1); show();
            steps[step].querySelector('legend')?.scrollIntoView({ block: 'nearest' });
        });
        previous.addEventListener('click', () => { step = Math.max(0, step - 1); show(); });
        // Reopen failed creation without discarding entered fields.
        if (root.querySelector('.validation-summary-errors') && !location.search.includes('Id=')) {
            const dialog = wizard.closest('dialog'); dialog.showModal();
        }
        show();
    }
    const review = root.querySelector('[data-feedback-review]');
    if (review && review.dataset.feedbackReadonly !== 'true') {
        let dirty = !!root.querySelector('.validation-summary-errors');
        current = { root, dirty: () => root.isConnected && dirty };
        const progress = review.querySelector('[data-feedback-progress]');
        const dirtyLabel = review.querySelector('[data-feedback-dirty]');
        const update = () => {
            dirty = true;
            const questions = review.querySelectorAll('.feedback-question').length;
            const answered = review.querySelectorAll('input[type=radio]:checked').length;
            progress.textContent = t('{0} of {1} answered', answered, questions);
            dirtyLabel.textContent = t('Unsaved changes'); dirtyLabel.dataset.feedbackDirtyState = 'unsaved';
        };
        review.addEventListener('input', update);
        review.addEventListener('submit', event => {
            if (event.submitter?.value === 'submit' && review.querySelectorAll('input[type=radio]:checked').length !== review.querySelectorAll('.feedback-question').length) {
                event.preventDefault(); review.querySelector('dialog[open]')?.close();
                const first = [...review.querySelectorAll('.feedback-question')].find(question => !question.querySelector('input:checked'));
                first?.scrollIntoView({ block: 'center' }); first?.querySelector('input')?.focus();
                dirtyLabel.textContent = t('Rate every question before submitting.'); delete dirtyLabel.dataset.feedbackDirtyState; return;
            }
            dirty = false;
        });
    }
    }
    window.addEventListener('beforeunload', event => {
        if (current?.dirty()) { event.preventDefault(); event.returnValue = ''; }
    });
    document.addEventListener('hrms:before-navigate', event => {
        if (current?.dirty() && !window.confirm(t('You have unsaved feedback. Leave without saving your draft?'))) event.preventDefault();
    });
    document.addEventListener('hrms:page-ready', attach);
    window.hrmsFeedback = { attach }; attach();
})();
