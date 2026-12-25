(() => {
    if (window.hrmsFeedback) { window.hrmsFeedback.attach(); return; }
    let current = null;
    const shareManager = (reviewee, reviewer) =>
        Boolean(reviewee?.dataset.feedbackSuperior) &&
        reviewee.dataset.feedbackSuperior === reviewer.dataset.feedbackSuperior;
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
    const addReviewer = root.querySelector('#feedback-add-reviewer form');
    if (addReviewer) {
        const reviewee = addReviewer.elements['Input.Employee'];
        const reviewer = addReviewer.elements['Input.Reviewer'];
        const perspective = addReviewer.elements['Input.Perspective'];
        const peerRound = addReviewer.dataset.feedbackKind === 'PEER';
        const updateReviewerOptions = () => {
            let available = 0;
            for (const option of reviewer.options) {
                if (!option.value) continue;
                option.hidden = option.disabled = option.value === reviewee.value ||
                    (peerRound && !shareManager(reviewee.selectedOptions[0], option));
                if (option.disabled && option.selected) reviewer.value = '';
                if (!option.disabled) available++;
            }
            addReviewer.querySelector('[data-feedback-no-peers]').hidden = !peerRound || available > 0;
        };
        reviewee.addEventListener('change', updateReviewerOptions);
        perspective.addEventListener('change', updateReviewerOptions);
        updateReviewerOptions();
    }
    const wizard = root.querySelector('[data-feedback-wizard]');
    if (wizard) {
        initCreateWizard(wizard);
        if (root.querySelector('.validation-summary-errors') && !location.search.includes('Id=')) {
            const dialog = wizard.closest('dialog');
            if (!dialog.open) dialog.showModal();
        }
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
    const questionLines = text => text.split(/\r\n|[\r\n]/).map(line => line.trim()).filter(Boolean);

    function initQuestionEditor(wizard) {
        const editor = wizard.querySelector('[data-feedback-question-editor]');
        if (!editor) return null;
        const source = wizard.elements['Input.Questions'];
        const rows = editor.querySelector('[data-feedback-question-rows]');
        const template = editor.querySelector('[data-feedback-question-row]');
        const add = editor.querySelector('[data-feedback-question-add]');
        const error = editor.querySelector('[data-feedback-question-error]');
        const paste = editor.querySelector('[data-feedback-paste-questions]');
        const pasteToggle = editor.querySelector('[data-feedback-paste-toggle]');
        const pastedText = paste.querySelector('textarea');
        const inputs = () => [...rows.querySelectorAll('[data-feedback-question-input]')];
        const questions = () => inputs().map(input => input.value.trim()).filter(Boolean);

        function sync() {
            inputs().forEach((input, index) => {
                const number = index + 1;
                input.setAttribute('aria-label', editor.dataset.questionLabel.replace('{0}', number));
                input.previousElementSibling.textContent = number;
            });
            add.disabled = rows.children.length >= 30;
            source.value = questions().join('\n');
            error.textContent = '';
        }

        function addRow(value = '') {
            const fragment = template.content.cloneNode(true);
            const input = fragment.querySelector('input');
            input.value = value;
            rows.append(fragment);
            return input;
        }

        function appendQuestions(lines) {
            const empty = inputs().filter(input => !input.value.trim());
            if (!lines.length || rows.children.length - empty.length + lines.length > 30 ||
                lines.some(line => line.length > 300)) {
                error.textContent = editor.dataset.questionError;
                return false;
            }
            let first;
            for (const line of lines) {
                const input = empty.shift() ?? addRow();
                input.value = line;
                first ??= input;
            }
            sync();
            first.focus();
            return true;
        }

        const initial = questionLines(source.value);
        for (const line of initial.length ? initial : ['']) addRow(line);
        sync();
        source.required = false;
        wizard.querySelector('[data-feedback-question-fallback]').hidden = true;
        editor.hidden = false;

        rows.addEventListener('input', sync);
        rows.addEventListener('click', event => {
            const remove = event.target.closest('[data-feedback-question-remove]');
            if (!remove) return;
            const row = remove.closest('li');
            const neighbour = row.nextElementSibling ?? row.previousElementSibling;
            row.remove();
            const focus = neighbour?.querySelector('input') ?? addRow();
            sync();
            focus.focus();
        });
        add.addEventListener('click', () => {
            const input = addRow();
            sync();
            input.focus();
        });
        editor.querySelector('[data-feedback-question-samples]').addEventListener('click', () => {
            const existing = new Set(questions());
            const samples = questionLines(editor.dataset.samples).filter(line => !existing.has(line));
            if (samples.length) appendQuestions(samples);
            else inputs()[0]?.focus();
        });
        function setPasteVisible(visible) {
            paste.hidden = !visible;
            pasteToggle.setAttribute('aria-expanded', String(visible));
            if (visible) pastedText.focus();
        }

        pasteToggle.addEventListener('click', () => setPasteVisible(paste.hidden));
        editor.querySelector('[data-feedback-question-import]').addEventListener('click', () => {
            if (!appendQuestions(questionLines(pastedText.value))) return;
            pastedText.value = '';
            setPasteVisible(false);
        });

        return {
            validate() {
                const lines = questions();
                if (lines.length && lines.length <= 30 && lines.every(line => line.length <= 300)) return true;
                error.textContent = editor.dataset.questionError;
                (inputs().find(input => input.value.trim().length > 300) ?? inputs()[0])?.focus();
                return false;
            },
            focus: () => inputs()[0]?.focus()
        };
    }

    function initCreateWizard(wizard, save) {
        const steps = [...wizard.querySelectorAll('[data-feedback-step]')];
        const markers = [...wizard.querySelectorAll('.feedback-steps li')];
        const previous = wizard.querySelector('[data-feedback-prev]');
        const next = wizard.querySelector('[data-feedback-next]');
        const submit = wizard.querySelector('[data-feedback-create-submit]');
        const error = wizard.querySelector('[data-feedback-wizard-error]');
        let step = 0;
        const questionEditor = initQuestionEditor(wizard);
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
        const relationshipFilter = wizard.querySelector('[data-feedback-relationship]');
        const relationshipLabels = new Map([...relationshipFilter.options].map(option => [option.value, option.textContent]));
        const reviewerInputs = [...wizard.querySelectorAll('input[name="Input.Reviewers"]')];
        const reviewerCounts = wizard.querySelector('[data-feedback-reviewer-counts]');
        const canReview = (reviewee, reviewer) => reviewee.value !== reviewer.value;
        const relationship = (reviewee, reviewer) => {
            if (reviewee.dataset.feedbackSuperior === reviewer.value) return 'MANAGER';
            if (reviewer.dataset.feedbackSuperior === reviewee.value) return 'DIRECT_REPORT';
            return shareManager(reviewee, reviewer) ? 'PEER' : 'COLLABORATOR';
        };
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
            const questions = questionLines(wizard.elements['Input.Questions'].value);
            const questionList = wizard.querySelector('[data-feedback-review-question-list]');
            questionList?.replaceChildren(...questions.map(question => {
                const item = document.createElement('li');
                item.textContent = question;
                return item;
            }));
            const totals = {
                reviewees: employees.length,
                reviewers: reviewers.length,
                assignments: counts.reduce((total, count) => total + count, 0),
                questions: questions.length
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
                coverage: counts.length > 0 && counts.every(count => count >= 3),
                distinct: new Set(reviewers.map(reviewer => reviewer.value)).size === reviewers.length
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
        function updateReviewerCounts() {
            const reviewers = selected('Reviewers');
            reviewerCounts.replaceChildren(...selected('Employees').map(reviewee => {
                const item = document.createElement('li');
                const count = reviewers.filter(reviewer => canReview(reviewee, reviewer)).length;
                item.textContent = t('{0}: {1} selected', reviewee.dataset.feedbackName, localNumber.format(count));
                item.dataset.ready = String(count >= 3);
                return item;
            }));
        }

        function updateReviewerChoices() {
            const reviewees = selected('Employees');
            let visibleCount = 0;
            for (const reviewer of reviewerInputs) {
                const matches = reviewees.filter(reviewee => canReview(reviewee, reviewer));
                const filter = relationshipFilter.value;
                const row = reviewer.closest('label');
                reviewer.disabled = matches.length === 0;
                if (reviewer.disabled) reviewer.checked = false;
                row.hidden = reviewer.disabled || (filter !== '' &&
                    !matches.some(reviewee => relationship(reviewee, reviewer) === filter));
                if (!row.hidden) visibleCount++;
                const assignment = row.querySelector('[data-feedback-reviewee-matches]');
                assignment.textContent = matches.map(reviewee =>
                    t('{0} · {1}', reviewee.dataset.feedbackName, relationshipLabels.get(relationship(reviewee, reviewer))))
                    .join(' • ');
            }
            wizard.querySelector('[data-feedback-no-reviewers]').hidden = visibleCount !== 0;
            updateReviewerCounts();
        }
        relationshipFilter.addEventListener('change', updateReviewerChoices);
        for (const reviewer of reviewerInputs) reviewer.addEventListener('change', updateReviewerCounts);
        next.addEventListener('click', () => {
            const invalid = [...steps[step].querySelectorAll('input,select,textarea')].find(control => !control.checkValidity());
            if (invalid) { invalid.reportValidity(); return; }
            if (step === 0 && questionEditor && !questionEditor.validate()) return;
            if (step === 1 && !selected('Employees').length) { error.textContent = t('Choose at least one employee receiving feedback.'); return; }
            if (step === 2) {
                const reviewers = selected('Reviewers');
                const missing = selected('Employees').filter(employee =>
                    reviewers.filter(reviewer => canReview(employee, reviewer)).length < 3);
                if (missing.length) {
                    error.textContent = t('Add reviewers for: {0}.',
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
                if (edit.dataset.feedbackEditField === 'Input.Questions' && questionEditor) questionEditor.focus();
                else if (edit.dataset.feedbackEditField) wizard.elements[edit.dataset.feedbackEditField]?.focus();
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
            if (save) {
                event.preventDefault();
                void save(wizard).finally(() => setSaving(false));
            }
        });
        if (!save) window.addEventListener('pageshow', () => setSaving(false));
        show();
    }

    document.addEventListener('click', event => {
        const opener = event.target.closest('[data-cycle-create-feedback], [data-cycle-view-feedback]');
        if (!opener || event.defaultPrevented || event.button !== 0 ||
            event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
        if (typeof HTMLDialogElement.prototype.showModal !== 'function') return;
        event.preventDefault();
        if (opener.hasAttribute('data-cycle-view-feedback')) openCycleRounds(opener);
        else openCycleCreate(opener);
    });

    function cycleFeedbackDialog(opener, mode) {
        const host = opener.closest('dialog') || opener.closest('.kpi-appraisal-page');
        if (!host || host.querySelector('.cycle-feedback-popup')) return null;

        const dialog = document.createElement('dialog');
        dialog.className = `feedback-dialog cycle-feedback-popup ${mode}`;
        const header = document.createElement('header');
        header.className = 'feedback-dialog-header';
        const heading = document.createElement('h2');
        heading.id = 'cycle-feedback-popup-heading';
        heading.tabIndex = -1;
        heading.textContent = opener.textContent.trim();
        dialog.setAttribute('aria-labelledby', heading.id);
        const close = document.createElement('button');
        close.type = 'button';
        close.className = 'feedback-icon-button';
        close.setAttribute('aria-label', t('Close'));
        close.textContent = '×';
        header.append(heading, close);
        const status = document.createElement('p');
        status.className = 'feedback-dialog-body';
        status.setAttribute('role', 'status');
        dialog.append(header, status);
        host.append(dialog);
        const request = new AbortController();

        close.addEventListener('click', () => dialog.close());
        dialog.addEventListener('close', () => {
            request.abort();
            dialog.remove();
            opener.focus({ preventScroll: true });
        }, { once: true });

        dialog.showModal();
        heading.focus();
        return { dialog, close, status, request };
    }

    function openCycleCreate(opener) {
        const popup = cycleFeedbackDialog(opener, 'feedback-create');
        if (!popup) return;
        const { dialog, close, status, request } = popup;
        const url = new URL(opener.href);
        url.searchParams.set('CycleCreatePopup', '1');
        status.textContent = t('Loading form…');
        let saving = false;
        dialog.addEventListener('cancel', e => { if (saving) e.preventDefault(); });

        function mount(html) {
            const source = new DOMParser().parseFromString(html, 'text/html').querySelector('[data-feedback-wizard]');
            if (!source) throw new Error('Create round form unavailable');
            const wizard = document.importNode(source, true);
            wizard.querySelector('header')?.remove();
            const ids = new Map();
            for (const element of wizard.querySelectorAll('[id]')) {
                const id = element.id;
                element.id = 'cycle-feedback-' + id;
                ids.set(id, element.id);
            }
            for (const attribute of ['for', 'aria-labelledby', 'aria-describedby', 'aria-controls', 'popovertarget'])
                wizard.querySelectorAll(`[${attribute}]`).forEach(element =>
                    element.setAttribute(attribute, element.getAttribute(attribute).split(/\s+/).map(id => ids.get(id) || id).join(' ')));
            const cycle = wizard.elements['Input.Cycle'];
            const cycleId = cycle.value;
            [...cycle.options].filter(option => option.value !== cycleId).forEach(option => option.remove());
            cycle.value = cycleId;
            status.remove();
            dialog.querySelector('form')?.remove();
            dialog.append(wizard);
            initCreateWizard(wizard, save);
            const error = wizard.querySelector('.validation-summary-errors');
            if (error) { error.tabIndex = -1; error.focus(); }
        }

        async function save(wizard) {
            saving = true;
            close.disabled = true;
            const endpoint = new URL(url);
            endpoint.searchParams.set('operation', 'create');
            try {
                const response = await fetch(endpoint, {
                    method: 'POST', body: new FormData(wizard), credentials: 'same-origin', signal: request.signal
                });
                if (!response.ok) throw new Error('Create round request failed');
                if (response.headers.get('content-type')?.includes('application/json')) {
                    const result = await response.json();
                    status.replaceChildren(document.createTextNode(result.message));
                    const link = document.createElement('a');
                    link.className = 'dashboard-button company-cancel-button';
                    link.href = result.url;
                    link.textContent = t('View');
                    status.append(document.createElement('br'), link);
                    wizard.replaceWith(status);
                } else {
                    mount(await response.text());
                }
            } catch {
                wizard.querySelector('[data-feedback-wizard-error]').textContent =
                    t('The server did not confirm the save. Your form is still here; check the record status before submitting again.');
            } finally {
                saving = false;
                close.disabled = false;
                if (status.isConnected) close.focus({ preventScroll: true });
            }
        }

        fetch(url, { credentials: 'same-origin', signal: request.signal, cache: 'no-store' })
            .then(async response => {
                if (!response.ok) throw new Error('Create round unavailable');
                const html = await response.text();
                if (dialog.open) mount(html);
            })
            .catch(() => {
                if (dialog.open) {
                    status.setAttribute('role', 'alert');
                    status.textContent = t('Could not load the form.');
                }
            });
    }

    function openCycleRounds(opener) {
        const popup = cycleFeedbackDialog(opener, 'cycle-feedback-rounds-popup');
        if (!popup) return;
        const { dialog, status, request } = popup;
        const url = new URL(opener.href);
        url.searchParams.set('handler', 'CycleRounds');
        status.textContent = t('Loading…');

        async function read(url, selector) {
            const response = await fetch(url, {
                credentials: 'same-origin', cache: 'no-store', signal: request.signal
            });
            if (!response.ok) throw new Error('Feedback rounds unavailable');
            const document = new DOMParser().parseFromString(await response.text(), 'text/html');
            const panel = document.querySelector(selector);
            if (!panel) throw new Error('Feedback content missing');
            return panel;
        }

        dialog.addEventListener('toggle', async event => {
            const round = event.target;
            if (!round.matches?.('[data-cycle-round-preview][open]') || round.dataset.loaded) return;
            round.dataset.loaded = 'true';
            const body = round.querySelector('[data-cycle-round-preview-body]');
            body.textContent = t('Loading…');
            body.setAttribute('aria-busy', 'true');
            try {
                const panel = await read(round.dataset.cycleRoundPreview, '[data-round-preview-content]');
                if (dialog.open) body.replaceChildren(panel);
            } catch {
                if (dialog.open) body.textContent = t('The page could not be opened. Your current page is still here.');
                delete round.dataset.loaded;
            } finally {
                body.removeAttribute('aria-busy');
            }
        }, true);

        read(url, '[data-cycle-feedback-rounds]').then(panel => {
            if (dialog.open) status.replaceWith(panel);
        }).catch(() => {
            if (!dialog.open) return;
            status.setAttribute('role', 'alert');
            status.textContent = t('The page could not be opened. Your current page is still here.');
        });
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
