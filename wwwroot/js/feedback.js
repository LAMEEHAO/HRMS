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
    const shareManager = (reviewee, reviewer) =>
        Boolean(reviewee?.dataset.feedbackSuperior) &&
        reviewee.dataset.feedbackSuperior === reviewer.dataset.feedbackSuperior;
    const addReviewer = root.querySelector('#feedback-add-reviewer form');
    if (addReviewer) {
        const reviewee = addReviewer.elements['Input.Employee'];
        const reviewer = addReviewer.elements['Input.Reviewer'];
        const perspective = addReviewer.elements['Input.Perspective'];
        const updateReviewerOptions = () => {
            let available = 0;
            for (const option of reviewer.options) {
                if (!option.value) continue;
                option.hidden = option.disabled = option.value === reviewee.value ||
                    (perspective.value === 'PEER' && !shareManager(reviewee.selectedOptions[0], option));
                if (option.disabled && option.selected) reviewer.value = '';
                if (!option.disabled) available++;
            }
            addReviewer.querySelector('[data-feedback-no-peers]').hidden = perspective.value !== 'PEER' || available > 0;
        };
        reviewee.addEventListener('change', updateReviewerOptions);
        perspective.addEventListener('change', updateReviewerOptions);
        updateReviewerOptions();
    }
    const wizard = root.querySelector('[data-feedback-wizard]');
    if (wizard) {
        const steps = [...wizard.querySelectorAll('[data-feedback-step]')];
        const markers = [...wizard.querySelectorAll('.feedback-steps li')];
        const previous = wizard.querySelector('[data-feedback-prev]');
        const next = wizard.querySelector('[data-feedback-next]');
        const submit = wizard.querySelector('[data-feedback-create-submit]');
        const error = wizard.querySelector('[data-feedback-wizard-error]');
        let step = 0;
        const cycle = wizard.elements['Input.Cycle'];
        const updateParticipantBadges = () => {
            for (const badge of wizard.querySelectorAll('[data-feedback-participant-badge]')) {
                const employee = badge.closest('label').querySelector('[data-feedback-cycles]');
                badge.hidden = !cycle.value || !employee.dataset.feedbackCycles.split(',').includes(cycle.value);
            }
        };
        cycle.addEventListener('change', updateParticipantBadges);
        updateParticipantBadges();
        const selected = name => [...wizard.querySelectorAll(`input[name="Input.${name}"]:checked`)];
        const perspective = wizard.elements['Input.Perspective'];
        const canReview = (reviewee, reviewer) =>
            reviewee.value !== reviewer.value && (perspective.value !== 'PEER' || shareManager(reviewee, reviewer));
        const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
        const localNumber = new Intl.NumberFormat(document.documentElement.lang || undefined);
        const localDate = new Intl.DateTimeFormat(document.documentElement.lang || undefined, {
            day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC'
        });
        const summary = wizard.querySelector('[data-feedback-summary]');
        const hasReviewTiles = Boolean(summary?.querySelector('[data-feedback-total]'));
        let reviewRender = 0;
        function renderSummary() {
            const render = ++reviewRender;
            const employees = selected('Employees');
            const reviewers = selected('Reviewers');
            const counts = employees.map(employee => reviewers.filter(reviewer => canReview(employee, reviewer)).length);
            const totals = {
                reviewees: employees.length,
                reviewers: reviewers.length,
                assignments: counts.reduce((total, count) => total + count, 0),
                questions: wizard.elements['Input.Questions'].value.split('\n').filter(question => question.trim()).length
            };
            if (!hasReviewTiles) {
                // A running development server can serve an older Razor view with current static files.
                if (!summary) return;
                const fields = [
                    ['Round', wizard.elements['Input.Name'].value],
                    ['Reviewees', totals.reviewees],
                    ['Reviewers', totals.reviewers],
                    ['Assignments', totals.assignments],
                    ['Deadline', wizard.elements['Input.Due'].value],
                    ['Questions', totals.questions]
                ];
                summary.replaceChildren();
                for (const [label, value] of fields) {
                    const name = document.createElement('span');
                    name.textContent = t(label);
                    const text = document.createElement('strong');
                    text.textContent = String(value);
                    summary.append(name, text);
                }
                return;
            }
            for (const [key, value] of Object.entries(totals)) {
                const tile = wizard.querySelector(`[data-feedback-total="${key}"]`);
                if (reducedMotion.matches) {
                    tile.textContent = localNumber.format(value);
                    continue;
                }
                tile.textContent = localNumber.format(0);
                const start = performance.now();
                const update = now => {
                    if (step !== 3 || render !== reviewRender) return;
                    const fraction = Math.min(1, Math.max(0, (now - start) / 500));
                    tile.textContent = localNumber.format(Math.round(value * (1 - (1 - fraction) ** 2)));
                    if (fraction < 1) requestAnimationFrame(update);
                };
                requestAnimationFrame(update);
            }
            wizard.querySelector('[data-feedback-round-name]').textContent = wizard.elements['Input.Name'].value.trim();
            wizard.querySelector('[data-feedback-cycle-name]').textContent = cycle.selectedOptions[0]?.textContent ?? '';
            const due = Date.parse(wizard.elements['Input.Due'].value + 'T00:00:00Z');
            const today = Date.parse(wizard.dataset.feedbackToday + 'T00:00:00Z');
            const days = Math.round((due - today) / 86400000);
            const countdown = wizard.querySelector('[data-feedback-countdown]');
            wizard.querySelector('[data-feedback-date]').textContent = Number.isFinite(due) ? localDate.format(due) : '—';
            countdown.hidden = !Number.isFinite(days);
            countdown.dataset.state = days < 0 ? 'overdue' : days <= 7 ? 'due-soon' : 'open';
            countdown.textContent = Number.isFinite(days)
                ? new Intl.RelativeTimeFormat(document.documentElement.lang || undefined, { numeric: 'auto' }).format(days, 'day')
                : '';
            const readiness = {
                coverage: counts.length > 0 && counts.every(count => count > 0),
                distinct: new Set(reviewers.map(reviewer => reviewer.value)).size === reviewers.length,
                perspective: counts.length > 0 && counts.every(count => count >= 3)
            };
            for (const [key, ready] of Object.entries(readiness)) {
                const check = wizard.querySelector(`[data-feedback-check="${key}"]`);
                check.querySelector('.feedback-check-ready').hidden = !ready;
                check.querySelector('.feedback-check-warning').hidden = ready;
                check.querySelector('small').hidden = ready;
            }
        }
        const show = () => {
            steps.forEach((element, index) => element.hidden = index !== step);
            markers.forEach((marker, index) => {
                if (index === step) marker.setAttribute('aria-current', 'step');
                else marker.removeAttribute('aria-current');
                marker.classList.toggle('is-complete', index < step);
                const button = marker.querySelector('button');
                if (button) button.disabled = index >= step;
            });
            previous.hidden = step === 0; next.hidden = step === steps.length - 1; submit.hidden = step !== steps.length - 1;
            if (step === 3) renderSummary();
            error.textContent = '';
        };
        const updateReviewerChoices = () => {
            const reviewees = selected('Employees');
            const choosingPeers = perspective.value === 'PEER';
            const names = people => people.map(person => person.dataset.feedbackName).join(', ');
            let available = 0;
            for (const reviewer of wizard.querySelectorAll('input[name="Input.Reviewers"]')) {
                const matches = reviewees.filter(reviewee => canReview(reviewee, reviewer));
                reviewer.disabled = matches.length === 0;
                const row = reviewer.closest('label');
                row.hidden = reviewer.disabled;
                const assignment = row.querySelector('[data-feedback-reviewee-matches]');
                assignment.hidden = reviewer.disabled;
                assignment.querySelector('span').textContent = reviewer.disabled ? '' :
                    t(choosingPeers ? 'Peer of {0}' : 'Reviews {0}', names(matches));

                const reporting = row.querySelector('[data-feedback-reporting-matches]');
                const reportingMatches = perspective.value === 'MANAGER'
                    ? matches.filter(reviewee => reviewee.dataset.feedbackSuperior === reviewer.value)
                    : perspective.value === 'DIRECT_REPORT'
                        ? matches.filter(reviewee => reviewer.dataset.feedbackSuperior === reviewee.value)
                        : [];
                reporting.hidden = reportingMatches.length === 0;
                reporting.querySelector('span').textContent = reporting.hidden ? '' :
                    t(perspective.value === 'MANAGER' ? 'Direct manager of {0}' : 'Reports directly to {0}', names(reportingMatches));

                if (reviewer.disabled) reviewer.checked = false;
                else available++;
            }
            wizard.querySelector('[data-feedback-no-peers]').hidden = perspective.value !== 'PEER' || available > 0;
        };
        perspective.addEventListener('change', updateReviewerChoices);
        next.addEventListener('click', () => {
            const invalid = [...steps[step].querySelectorAll('input,select,textarea')].find(control => !control.checkValidity());
            if (invalid) { invalid.reportValidity(); return; }
            if (step === 1 && !selected('Employees').length) { error.textContent = t('Choose at least one employee receiving feedback.'); return; }
            if (step === 2) {
                const reviewers = selected('Reviewers');
                const missing = selected('Employees').filter(employee =>
                    reviewers.filter(reviewer => canReview(employee, reviewer)).length < 3);
                if (missing.length) {
                    error.textContent = t('These employees need at least 3 eligible reviewers: {0}.',
                        missing.map(employee => employee.dataset.feedbackName).join(', '));
                    return;
                }
            }
            if (step === 1) updateReviewerChoices();
            step = Math.min(steps.length - 1, step + 1); show();
            focusStep();
        });
        const focusStep = () => {
            const legend = steps[step].querySelector('legend');
            legend.tabIndex = -1;
            legend.focus();
        };
        previous.addEventListener('click', () => { step = Math.max(0, step - 1); show(); focusStep(); });
        for (const edit of wizard.querySelectorAll('[data-feedback-edit]')) {
            edit.addEventListener('click', () => {
                const target = Number(edit.dataset.feedbackEdit);
                if (target >= step) return;
                step = target;
                show();
                if (edit.dataset.feedbackEditField) wizard.elements[edit.dataset.feedbackEditField]?.focus();
                else focusStep();
            });
        }
        const setSaving = saving => {
            if (saving) wizard.setAttribute('aria-busy', 'true');
            else wizard.removeAttribute('aria-busy');
            const normalLabel = submit.querySelector('[data-feedback-submit-label]');
            const savingLabel = submit.querySelector('[data-feedback-saving-label]');
            if (normalLabel && savingLabel) {
                normalLabel.hidden = saving;
                savingLabel.hidden = !saving;
            }
            submit.disabled = saving;
            previous.disabled = saving;
        };
        wizard.addEventListener('submit', event => {
            if (step !== steps.length - 1 || wizard.hasAttribute('aria-busy')) {
                event.preventDefault();
                return;
            }
            setSaving(true);
        });
        window.addEventListener('pageshow', () => setSaving(false));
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
