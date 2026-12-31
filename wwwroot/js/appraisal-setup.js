(() => {
    const translate = (text, ...values) => typeof window.t === 'function'
        ? window.t(text, ...values)
        : text.replace(/\{(\d+)\}/g, (_, index) => values[index]);
    const day = 86400000;
    const dateValue = input => Date.parse(input.value + 'T00:00:00Z');
    const dateString = value => new Date(value).toISOString().slice(0, 10);

    function setDisabledTooltip(button, wrapper, reason) {
        button.disabled = Boolean(reason);
        wrapper.title = reason;
        wrapper.tabIndex = reason ? 0 : -1;
        if (reason) wrapper.setAttribute('aria-label', reason);
        else wrapper.removeAttribute('aria-label');
    }

    function addDateDisplay(input) {
        const control = document.createElement('span');
        control.className = 'cycle-date-display';
        const display = document.createElement('span');
        display.className = 'cycle-date-text';
        display.setAttribute('aria-hidden', 'true');
        input.before(control);
        control.append(input, display);
        return display;
    }

    function initManagerScroll(form, signal) {
        const list = form.querySelector('.cycle-manager-list');
        const hint = form.querySelector('[data-manager-scroll-hint]');
        if (!list || !hint) return () => {};

        const update = () => {
            const remaining = list.scrollHeight - list.clientHeight;
            const overflows = list.clientHeight > 0 && remaining > 1;
            hint.hidden = !overflows;
            if (overflows) list.tabIndex = 0;
            else list.removeAttribute('tabindex');
            list.classList.toggle('can-scroll-down', overflows && remaining - list.scrollTop > 1);
        };

        list.addEventListener('scroll', update, { passive: true, signal });
        const observer = new ResizeObserver(update);
        observer.observe(list);
        signal?.addEventListener('abort', () => observer.disconnect(), { once: true });
        update();
        return update;
    }

    function initEditCycle(form, signal, baseline) {
        const body = form.querySelector('[data-cycle-body]');
        const fields = [...form.querySelectorAll('[data-edit-label]')];
        const managers = form.querySelector('[data-edit-managers]');
        const managerRows = [...form.querySelectorAll('[data-manager-row]')];
        const managerInputs = managerRows.map(row => row.querySelector('input'));
        const search = form.querySelector('[data-manager-search]');
        const updateManagerScroll = initManagerScroll(form, signal);
        const reason = form.elements.namedItem('Input.Reason');
        const template = form.elements.namedItem('Input.TemplateVersionId');
        const picker = form.querySelector('[data-edit-template-picker]');
        const choices = [...picker.querySelectorAll('[data-edit-template-choice]')];
        const deadlines = [...form.querySelectorAll('[data-edit-deadline]')];
        const first = form.elements.namedItem('Input.PeriodStart');
        const last = form.elements.namedItem('Input.PeriodEnd');
        const dated = [first, last, ...deadlines].map(input => ({ input, display: addDateDisplay(input) }));
        const formatter = new Intl.DateTimeFormat('en-GB', { day: '2-digit', month: 'short', year: 'numeric', timeZone: 'UTC' });
        const formatted = value => value ? formatter.format(new Date(value + 'T00:00:00Z')) : '—';
        const selectedTemplate = value => choices.find(choice => choice.dataset.editTemplateChoice === value);
        const managerNames = new Map(managerRows.map((row, index) => [managerInputs[index].value, row.querySelector('[data-manager-name]').textContent]));
        const valueOf = field => field === managers ? managerInputs.filter(input => input.checked).map(input => input.value).join(',') : field.value;
        const textOf = (field, value) => {
            if (!value) return '—';
            if (field === managers) return value.split(',').map(id => managerNames.get(id)).join(', ');
            if (field === template) return selectedTemplate(value)?.dataset.templateName || value;
            return field.type === 'date' ? formatted(value) : value;
        };
        if (reason) {
            reason.dataset.editLabel = translate('Reason for changing the cycle');
            fields.push(reason);
        }
        // Keep the initial values when a server validation response replaces the form.
        const key = field => field === managers ? 'Input.CycleManagerIds' : field.name;
        for (const field of fields) if (!baseline.has(key(field))) baseline.set(key(field), valueOf(field));

        const save = form.querySelector('[data-edit-save]');
        const failure = form.querySelector('[data-edit-save-error]');
        const all = form.querySelector('[data-edit-reset-all]');
        const diff = form.querySelector('[data-edit-diff]');
        const hint = form.querySelector('[data-edit-no-changes]');
        const reset = field => {
            const value = baseline.get(key(field));
            if (field === managers) managerInputs.forEach(input => { input.checked = value.split(',').includes(input.value); });
            else field.value = value;
        };
        const changes = () => fields.filter(field => valueOf(field) !== baseline.get(key(field)));
        const setError = (element, message) => {
            element.textContent = message;
            element.hidden = !message;
        };
        function refresh() {
            const syncTemplate = selectedTemplate(template.value);
            form.querySelector('[data-edit-template-summary]').replaceChildren(...(syncTemplate
                ? [...syncTemplate.children].map(item => item.cloneNode(true))
                : [document.createTextNode(translate('No template selected'))]));
            choices.forEach(choice => choice.setAttribute('aria-pressed', String(choice === syncTemplate)));

            if (managers) {
                const chosen = managerInputs.filter(input => input.checked);
                form.querySelector('[data-edit-manager-hint]').classList.toggle('cycle-field-error', chosen.length === 0);
                form.querySelector('[data-manager-chips]').replaceChildren(...chosen.map(input => {
                    const chip = document.createElement('button');
                    chip.type = 'button';
                    const name = managerNames.get(input.value);
                    chip.append(input.closest('label').querySelector('.cycle-manager-avatar').cloneNode(true), name + ' ×');
                    chip.setAttribute('aria-label', translate('Remove {0}', name));
                    chip.addEventListener('click', () => { input.checked = false; refresh(); search.focus(); });
                    return chip;
                }));
            }
            for (const { input, display } of dated) {
                display.textContent = input.value ? formatted(input.value) : '';
                display.parentElement.classList.toggle('has-value', Boolean(input.value));
            }
            const start = dateValue(first), end = dateValue(last);
            const length = (end - start) / day + 1;
            form.querySelector('[data-edit-cycle-length]').textContent = length > 0 ? translate('Cycle length: {0} days', length) : '';
            setError(form.querySelector('[data-edit-period-error]'), length < 1
                ? translate('The review period must end on or after its start.') : '');

            const timeline = [first, ...deadlines, last];
            form.querySelector('[data-edit-timeline]').replaceChildren(...timeline.map((input, timelineIndex) => {
                const index = timelineIndex - 1;
                const boundary = input === first || input === last;
                const lower = index > 0 ? dateValue(deadlines[index - 1]) : start;
                const current = dateValue(input);
                const gap = (current - lower) / day;
                if (!boundary) setError(input.closest('label').querySelector('[data-edit-stage-error]'), current < lower
                    ? translate('This deadline must be on or after the previous date.')
                    : index === deadlines.length - 1 && current < end
                        ? translate('HR finalization must be on or after the end of the review period.') : '');
                const row = document.createElement('li');
                const name = document.createElement('strong');
                const date = document.createElement('span');
                name.textContent = input.dataset.editLabel;
                date.textContent = formatted(input.value);
                row.append(name, date);
                if (!boundary && gap >= 0) {
                    const chip = document.createElement('span');
                    chip.className = 'cycle-timeline-gap';
                    chip.classList.toggle('is-short', gap < 3);
                    chip.textContent = translate(gap === 1 ? '{0} day' : '{0} days', gap);
                    row.prepend(chip);
                    row.classList.toggle('is-short', gap < 3);
                }
                return row;
            }));
            const modified = changes();
            hint.hidden = modified.length > 0;
            all.hidden = modified.length === 0;
            setDisabledTooltip(save, save.parentElement, modified.length ? '' : translate('No changes yet'));
            diff.replaceChildren(...modified.map(field => {
                const row = document.createElement('div');
                const title = document.createElement('dt');
                title.textContent = field.dataset.editLabel;
                const detail = document.createElement('dd');
                detail.textContent = textOf(field, baseline.get(key(field))) + ' → ' + textOf(field, valueOf(field));
                const undo = document.createElement('button');
                undo.type = 'button';
                undo.className = 'cycle-wizard-link cycle-wizard-ghost';
                undo.textContent = translate('Reset');
                undo.setAttribute('aria-label', translate('Reset {0}', field.dataset.editLabel));
                undo.addEventListener('click', () => {
                    reset(field);
                    refresh();
                    (field === managers ? search : field === template ? form.querySelector('[data-edit-template-open]') : field)?.focus();
                });
                row.append(title, detail, undo);
                return row;
            }));
        }
        form.addEventListener('input', event => {
            if (event.target === search) {
                const query = search.value.trim().toLowerCase();
                managerRows.forEach(row => { row.hidden = !row.textContent.toLowerCase().includes(query); });
                updateManagerScroll();
            } else refresh();
        });
        all.addEventListener('click', () => {
            fields.forEach(reset);
            refresh();
            fields[0]?.focus();
        });
        const pickerTrigger = form.querySelector('[data-edit-template-open]');
        pickerTrigger?.addEventListener('click', () => picker.showModal());
        picker.querySelector('[data-edit-template-close]').addEventListener('click', () => picker.close());
        choices.forEach(choice => choice.addEventListener('click', () => {
            template.value = choice.dataset.editTemplateChoice;
            picker.close();
            refresh();
        }));
        form.addEventListener('submit', () => { failure.hidden = true; });
        form.addEventListener('hrms:cycle-edit-save-failed', event => {
            event.preventDefault();
            failure.hidden = false;
            failure.querySelector('button').focus();
        });
        failure.querySelector('button').addEventListener('click', () => form.requestSubmit(save));
        const syncScroll = () => form.classList.toggle('cycle-more-below', body.scrollHeight - body.clientHeight - body.scrollTop > 1);
        body.addEventListener('scroll', syncScroll, { passive: true, signal });
        const observer = new ResizeObserver(syncScroll);
        observer.observe(body);
        observer.observe(form.querySelector('.cycle-edit-layout'));
        signal.addEventListener('abort', () => observer.disconnect(), { once: true });
        refresh();
        return () => changes().length > 0;
    }

    function initCycle(form, popupSignal) {
        const steps = [...form.querySelectorAll('[data-cycle-step]')];
        const stepper = form.querySelector('[data-cycle-stepper]');
        const body = form.querySelector('[data-cycle-body]');
        const layout = form.querySelector('.cycle-wizard-layout');
        const summary = form.querySelector('[data-cycle-preview]');
        const back = form.querySelector('[data-cycle-back]');
        const next = form.querySelector('[data-cycle-next]');
        const save = form.querySelector('.company-primary-button[value="save-cycle"]');
        const draft = form.querySelector('[data-cycle-draft]');
        const nextWrap = form.querySelector('[data-cycle-next-wrap]');
        const draftWrap = form.querySelector('[data-cycle-draft-wrap]');
        const managerOptions = form.querySelector('[data-cycle-manager-options]');
        const missingManager = () => managerOptions && !managerOptions.querySelector('input:checked');
        const stepCaption = form.querySelector('[data-step-caption]');
        const managerSearch = form.querySelector('[data-manager-search]');
        const managerRows = [...form.querySelectorAll('[data-manager-row]')];
        const managerChips = form.querySelector('[data-manager-chips]');
        const updateManagerScroll = initManagerScroll(form, popupSignal);
        const deadlineSummary = form.querySelector('[data-deadline-summary]');
        const warning = form.querySelector('[data-timeline-warning]');
        const reviewReady = form.querySelector('[data-cycle-ready]');
        const reviewIssues = form.querySelector('[data-cycle-review-issues]');
        const reviewTemplate = form.querySelector('[data-review-template]');
        const reviewPeriod = form.querySelector('[data-review-period]');
        const reviewDeadlines = form.querySelector('[data-review-deadlines]');
        const reviewWarning = form.querySelector('[data-review-warning]');
        const summaryProgress = form.querySelector('[data-summary-progress]');
        const saveWrap = form.querySelector('[data-cycle-save-wrap]');
        const displayDate = new Intl.DateTimeFormat('en-GB', { day: '2-digit', month: 'short', year: 'numeric', timeZone: 'UTC' });
        const field = name => form.elements.namedItem('Input.' + name);
        const start = field('PeriodStart');
        const end = field('PeriodEnd');
        const deadlines = ['GoalsDue', 'SelfDue', 'ManagerDue', 'FinalizationDue'].map(field);
        const preview = form.querySelector('[data-deadline-preview]');
        const templateSearch = form.querySelector('[data-cycle-template-search]');
        const choices = [...form.querySelectorAll('[data-choice-title]')];
        let current = 0;
        let furthestStep = 0;
        let dirty = false;
        const selected = () => choices.find(choice => choice.checked);
        const suggest = () => {
            const first = dateValue(start), last = dateValue(end);
            if (!Number.isFinite(first) || !Number.isFinite(last) || last < first) return;
            deadlines.forEach((input, index) => {
                input.value = dateString(first + Math.round((last - first) / day * (index + 1) / 4) * day);
            });
            dirty = true;
            update();
        };
        const stageName = input => input.closest('label').querySelector('[data-stage-title]').dataset.stageTitle;
        const format = input => Number.isFinite(dateValue(input)) ? displayDate.format(dateValue(input)) : '';
        const formattedDates = [start, end, ...deadlines].map(input => {
            const display = addDateDisplay(input);
            const control = display.parentElement;
            return { input, display, control };
        });
        const renderValues = (target, values) => {
            target.replaceChildren(...values.map(([term, value]) => {
                const row = document.createElement('div');
                const title = document.createElement('dt');
                const detail = document.createElement('dd');
                title.textContent = term;
                detail.textContent = value || '—';
                if (value) detail.title = value;
                row.append(title, detail);
                return row;
            }));
        };
        const managerName = row => row.querySelector('[data-manager-name]').textContent;
        const managerAvatar = row => row.querySelector('.cycle-manager-avatar').cloneNode(true);
        const renderMilestone = (name, value) => {
            const row = document.createElement('li');
            const stage = document.createElement('strong');
            const date = document.createElement('span');
            stage.textContent = name;
            date.textContent = value || '—';
            date.className = 'cycle-milestone-date';
            row.append(stage, date);
            return row;
        };
        const filterManagers = () => {
            const query = managerSearch?.value.trim().toLowerCase() || '';
            managerRows.forEach(row => { row.hidden = !row.textContent.toLowerCase().includes(query); });
            updateManagerScroll();
        };
        const issues = () => [
            (![field('Code'), field('Name')].every(input => input.value.trim()) ||
                !start.validity.valid || !end.validity.valid) && [0, translate('Complete the cycle details and review period.')],
            missingManager() && [0, translate('Select at least one cycle manager.')],
            !selected() && [1, translate('Choose a published template.')],
            deadlines.some(input => !input.validity.valid) && [2, translate('Review the stage deadlines.')]
        ].filter(Boolean);
        const syncScroll = () => {
            form.classList.toggle('cycle-more-below', body.scrollHeight - body.clientHeight - body.scrollTop > 1);
            form.classList.toggle('cycle-scrolled', body.scrollTop > 1);
        };
        if (popupSignal) {
            body.addEventListener('scroll', syncScroll, { passive: true, signal: popupSignal });
            const observer = new ResizeObserver(syncScroll);
            observer.observe(body);
            observer.observe(layout);
            popupSignal.addEventListener('abort', () => observer.disconnect(), { once: true });
        }

        function renderReviewTimeline(first, last, length) {
            const milestones = [
                [translate('Start'), start],
                ...deadlines.map(input => [stageName(input), input])
            ];
            const finalDeadline = dateValue(deadlines[deadlines.length - 1]);
            if (Number.isFinite(last) && last !== finalDeadline) {
                milestones.push([translate('Review period ends'), end]);
            }

            const warnings = [];
            reviewDeadlines.replaceChildren(...milestones.map(([name, input], index) => {
                const row = renderMilestone(name, format(input));
                if (input === end) row.classList.add('is-period-end');

                const nextMilestone = milestones[index + 1];
                if (!nextMilestone) return row;
                const [nextName, nextDate] = nextMilestone;
                const days = (dateValue(nextDate) - dateValue(input)) / day;
                if (!Number.isFinite(days)) return row;

                const distance = Math.abs(days);
                const chip = document.createElement('span');
                const duration = translate(distance === 1 ? '{0} day' : '{0} days', distance);
                chip.className = 'cycle-review-gap';
                chip.textContent = days < 0 ? '−' + duration : duration;
                if (days < 0) chip.setAttribute('aria-label', translate('{0} earlier', duration));
                if (distance < 3) {
                    chip.classList.add('is-short');
                    warnings.push(days === 0
                        ? translate('{0} and {1} fall on the same day', name, nextName)
                        : translate('{0} and {1} are {2} apart', name, nextName, duration));
                }
                row.append(chip);
                return row;
            }));
            reviewPeriod.hidden = !Number.isFinite(first) || !Number.isFinite(last) || length < 1;
            reviewPeriod.textContent = reviewPeriod.hidden ? '' : translate('Review period: {0} → {1} · {2}',
                format(start), format(end), translate(length === 1 ? '{0} day' : '{0} days', length));
            reviewWarning.hidden = warnings.length === 0;
            reviewWarning.textContent = warnings.join(' · ');
        }

        function update() {
            const first = dateValue(start), last = dateValue(end);
            const length = (last - first) / day + 1;
            end.setCustomValidity(length < 1 ? translate('The review period must end on or after its start.') : '');
            form.querySelector('[data-cycle-length]').textContent = length > 0
                ? translate('Cycle length: {0} days', length) : '';
            deadlines.forEach((input, index) => {
                const lower = index ? dateValue(deadlines[index - 1]) : first;
                const value = dateValue(input);
                input.setCustomValidity(value < lower
                    ? translate('This deadline must be on or after the previous date.')
                    : index === 3 && value < last ? translate('HR finalization must be on or after the end of the review period.') : '');
            });
            const showError = (selector, input) => {
                const notice = form.querySelector(selector);
                const message = input?.validity.customError ? input.validationMessage : '';
                notice.textContent = message;
                notice.hidden = !message;
            };
            showError('[data-period-error]', end);
            formattedDates.forEach(({ input, display, control }) => {
                display.textContent = format(input);
                control.classList.toggle('has-value', Boolean(display.textContent));
            });
            deadlines.forEach(input => {
                const error = input.closest('label').querySelector('[data-stage-error]');
                error.textContent = input.validity.customError ? input.validationMessage : '';
                error.hidden = !error.textContent;
            });
            const chosenManagers = managerRows.filter(row => row.querySelector('input').checked);
            managerChips.replaceChildren(...chosenManagers.map(row => {
                const chip = document.createElement('button');
                chip.type = 'button';
                chip.append(managerAvatar(row), managerName(row) + ' ×');
                chip.setAttribute('aria-label', translate('Remove {0}', managerName(row)));
                chip.addEventListener('click', () => {
                    row.querySelector('input').checked = false;
                    form.dispatchEvent(new Event('change', { bubbles: true }));
                    update();
                    managerSearch.focus();
                });
                return chip;
            }));
            const deadlineValues = deadlines.map(input => [stageName(input), format(input)]);
            const cycleValues = [
                [translate('Cycle name'), field('Name').value.trim()],
                [translate('Cycle code'), field('Code').value.trim()],
                [translate('Review period'), length > 0 ? `${format(start)} → ${format(end)}` : '']
            ];
            const managerValues = [[translate('Cycle managers'), chosenManagers.map(managerName).join(', ')]];
            const template = selected()?.dataset;
            const templateValues = [[translate('Published template'), template?.choiceTitle || '']];
            renderValues(form.querySelector('[data-review-values="Cycle"]'), cycleValues);
            reviewTemplate.replaceChildren(...[template?.choiceTitle, template?.choiceVersion, template?.choiceSections, template?.choiceWeights]
                .filter(Boolean).map(value => {
                    const chip = document.createElement('li');
                    chip.textContent = value;
                    return chip;
                }));
            form.querySelector('[data-review-managers]').replaceChildren(...chosenManagers.map(row => {
                const chip = document.createElement('li');
                chip.append(managerAvatar(row), managerName(row));
                return chip;
            }));
            renderReviewTimeline(first, last, length);
            const problems = issues();
            const incomplete = new Set(problems.map(([index]) => index));
            const completed = steps.filter((_, index) => index < furthestStep && !incomplete.has(index));
            summaryProgress.textContent = translate('{0} of {1} steps complete', completed.length, steps.length);
            summaryProgress.style.setProperty('--steps-complete', completed.length / steps.length * 100 + '%');
            const summaryValues = { Cycle: [...cycleValues, ...managerValues], Template: templateValues, Deadlines: deadlineValues };
            summary.querySelectorAll('[data-summary-group]').forEach((group, index) => {
                const key = group.dataset.summaryGroup;
                const values = summaryValues[key].filter(([, value]) => value);
                group.hidden = !values.length || index >= furthestStep || incomplete.has(index) || (key === 'Deadlines' && current === 2);
                if (!group.hidden) renderValues(group.querySelector('dl'), values);
            });

            const timelineEvents = [
                { name: translate('Review period starts'), input: start },
                ...deadlines.map(input => ({ name: stageName(input), input, deadline: true })),
                { name: translate('Review period ends'), input: end }
            ].filter(({ input }) => Number.isFinite(dateValue(input)))
                .sort((left, right) => dateValue(left.input) - dateValue(right.input));
            let previousDeadline;
            let sameDeadline = false;
            let shortStage = false;
            const datesShareDeadline = value => deadlines.filter(input => dateValue(input) === value).length > 1;
            preview.replaceChildren(...timelineEvents.map(({ name, input, deadline }, index) => {
                const row = renderMilestone(name, format(input));
                const value = dateValue(input);
                const previous = timelineEvents[index - 1];
                const gap = previous ? (value - dateValue(previous.input)) / day : null;
                const stageGap = (value - (previousDeadline ?? first)) / day;
                const shared = deadline && datesShareDeadline(value);
                const short = deadline && (shared || (stageGap >= 0 && stageGap < 3));
                row.classList.toggle('is-short', short);
                if (deadline) {
                    shortStage ||= short;
                    sameDeadline ||= shared;
                    previousDeadline = value;
                }
                if (gap !== null) {
                    const chip = document.createElement('span');
                    chip.className = 'cycle-timeline-gap';
                    chip.classList.toggle('is-short', short && gap < 3);
                    chip.textContent = translate(gap === 1 ? '{0} day' : '{0} days', gap);
                    row.prepend(chip);
                }
                return row;
            }));
            warning.hidden = !shortStage;
            warning.textContent = sameDeadline ? translate('Some deadlines share the same date.') : translate('A stage has less than 3 days.');
            reviewReady.hidden = problems.length > 0;
            reviewIssues.hidden = problems.length === 0;
            reviewReady.parentElement.classList.toggle('has-issues', problems.length > 0);
            reviewIssues.replaceChildren(...problems.map(([index, message]) => {
                const item = document.createElement('li');
                const link = document.createElement('button');
                link.type = 'button';
                link.className = 'cycle-wizard-link';
                link.textContent = message;
                link.addEventListener('click', () => show(index));
                item.append(link);
                return item;
            }));
            const code = field('Code').value.trim();
            const name = field('Name').value.trim();
            const reason = current === 0 && (!code || !name) ? translate('Enter a cycle code and name to continue.')
                : current === 0 && missingManager() ? translate('Select at least one cycle manager to continue.')
                : current === 0 && (!start.validity.valid || !end.validity.valid) ? translate('Enter a valid review period.')
                : current === 1 && !selected() ? translate('Choose a published template to continue.')
                : current === 2 && deadlines.some(input => !input.validity.valid) ? translate('Review the stage deadlines to continue.') : '';
            setDisabledTooltip(next, nextWrap, reason);
            const unfinished = current === 0 && (!code || !name || missingManager() || !selected()
                || steps.slice(0, 3).some(step => [...step.querySelectorAll('input,select')].some(input => !input.validity.valid)));
            setDisabledTooltip(save, saveWrap, problems[0]?.[1] || '');
            setDisabledTooltip(draft, draftWrap, unfinished ? translate('Complete the cycle details, select a template and confirm the deadlines before saving a draft.') : '');
        }
        function show(index, moveFocus = true) {
            current = index;
            furthestStep = Math.max(furthestStep, index);
            const reviewing = index === steps.length - 1;
            summary.hidden = reviewing;
            layout.classList.toggle('is-review', reviewing);
            steps.forEach((step, position) => { step.hidden = position !== index; });
            [...stepper.children].forEach((step, position) => {
                step.classList.toggle('is-complete', position < index);
                step.querySelector('[data-step-back]').disabled = position >= index;
                if (position === index) step.setAttribute('aria-current', 'step');
                else step.removeAttribute('aria-current');
            });
            back.hidden = index === 0;
            nextWrap.hidden = index === steps.length - 1;
            saveWrap.hidden = !nextWrap.hidden;
            draftWrap.hidden = index !== 0 && index !== steps.length - 1;
            form.dataset.cycleStepIndex = String(index);
            stepCaption.textContent = translate('Step {0} of {1}', index + 1, steps.length);
            stepCaption.hidden = false;
            deadlineSummary.hidden = index !== 2;
            if (index === 0) updateManagerScroll();
            update();
            if (moveFocus) {
                const heading = steps[index].querySelector('h3');
                heading.tabIndex = -1;
                body.scrollTop = 0;
                heading.focus({ preventScroll: Boolean(popupSignal) });
            }
            if (popupSignal) syncScroll();
        }
        form.noValidate = true;
        form.addEventListener('input', event => {
            if (event.target === templateSearch) {
                const query = templateSearch.value.trim().toLowerCase();
                choices.forEach(choice => {
                    const item = choice.closest('[data-cycle-template-card]');
                    item.hidden = !choice.checked && !item.textContent.toLowerCase().includes(query);
                });
                return;
            }
            if (event.target === managerSearch) { filterManagers(); return; }
            dirty = true;
            update();
        });
        form.querySelectorAll('[data-step-back]').forEach((button, index) => {
            button.addEventListener('click', () => show(index));
        });
        form.querySelectorAll('[data-edit-cycle-step]').forEach(button => {
            button.addEventListener('click', () => show(Number(button.dataset.editCycleStep)));
        });
        const panel = form.querySelector('[data-template-preview-panel]');
        if (panel) {
            const title = panel.querySelector('[data-template-preview-title]');
            const content = panel.querySelector('[data-template-preview-content]');
            let opener;
            form.querySelectorAll('[data-template-preview]').forEach(button => {
                button.addEventListener('click', () => {
                    const card = button.closest('[data-cycle-template-card]');
                    opener = button;
                    title.textContent = card.querySelector('[data-choice-title]').dataset.choiceTitle;
                    content.replaceChildren(card.querySelector('template').content.cloneNode(true));
                    panel.showModal();
                    title.focus({ preventScroll: true });
                });
            });
            panel.querySelector('[data-template-preview-close]').addEventListener('click', () => panel.close());
            panel.addEventListener('close', () => opener?.focus({ preventScroll: true }));
        }
        form.querySelector('[data-generate-cycle-code]').addEventListener('click', () => {
            const year = start.value.slice(0, 4) || new Date().getFullYear();
            const random = crypto.getRandomValues(new Uint32Array(1))[0].toString(36).toUpperCase();
            field('Code').value = `APPRAISAL-${year}-${random}`;
            field('Code').dispatchEvent(new Event('input', { bubbles: true }));
            field('Code').focus();
        });
        const invalidIn = step => [...step.querySelectorAll('input, select')].find(input => !input.checkValidity());
        const advance = () => {
            const invalid = invalidIn(steps[current]);
            if (invalid) {
                if (invalid.type === 'radio') invalid.closest('[data-cycle-template-card]').hidden = false;
                invalid.reportValidity();
            }
            else if (current === 0 && deadlines.every(input => input.value === deadlines[0].value)) {
                suggest();
                show(current + 1);
            } else if (current < steps.length - 1 && !next.disabled) show(current + 1);
        };
        back.addEventListener('click', () => show(current - 1));
        next.addEventListener('click', advance);
        form.addEventListener('submit', event => {
            if (current < steps.length - 1 && (current !== 0 || event.submitter !== draft)) {
                event.preventDefault();
                if (!next.disabled) advance();
                return;
            }
            const problems = issues();
            if (problems.length && current === steps.length - 1) {
                event.preventDefault();
                show(problems[0][0]);
                return;
            }
            const invalidStep = steps.findIndex(step => invalidIn(step));
            if (invalidStep >= 0) {
                event.preventDefault();
                show(invalidStep);
                invalidIn(steps[invalidStep]).reportValidity();
                return;
            }
            dirty = false;
            form.classList.toggle('cycle-adding', event.submitter === save);
        });
        const prompt = translate('Leave this cycle without saving your changes?');
        if (!popupSignal) form.closest('.appraisal-cycles-page').addEventListener('click', event => {
            if (!dirty || !event.target.closest('a[href]') || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
            if (window.confirm(prompt)) dirty = false;
            else {
                event.preventDefault();
                event.stopPropagation();
            }
        }, true);
        window.addEventListener('beforeunload', event => {
            if (form.isConnected && dirty) { event.preventDefault(); event.returnValue = ''; }
        }, { signal: popupSignal });
        const suggestion = form.querySelector('[data-suggest-dates]');
        suggestion.hidden = false;
        const applySuggestedDates = () => {
            suggest();
            form.dispatchEvent(new Event('change', { bubbles: true }));
        };
        suggestion.addEventListener('click', applySuggestedDates);
        form.querySelector('[data-reset-dates]').addEventListener('click', applySuggestedDates);
        stepper.hidden = false;
        preview.hidden = false;
        show(0, false);
    }

    function initBuilder(form) {
        const root = form.querySelector('[data-sections]');
        const creating = Boolean(form.closest(".create-template-editor"));
        const save = [...form.querySelectorAll('[value="save-template"]')];
        const weights = () => [...root.querySelectorAll('input[name$=".Weight"]')]
            .filter(input => !input.name.includes('.Criteria['));
        function render() {
            const fields = weights();
            if (!creating) fields.forEach(input => {
                if (input.previousElementSibling?.type !== 'range') {
                    const slider = document.createElement('input');
                    slider.type = 'range'; slider.min = '0'; slider.max = '100'; slider.step = '0.01';
                    slider.setAttribute('aria-label', translate('Section weight (%)'));
                    slider.addEventListener('input', () => { input.value = slider.value; render(); });
                    input.before(slider);
                }
                input.previousElementSibling.value = input.value || '0';
            });
            const cents = fields.reduce((sum, input) => sum + Math.round(Number(input.value) * 100), 0);
            form.querySelector('[data-summary-name]').textContent = form.elements.namedItem('Input.Name').value.trim() || (creating ? '' : translate('New template'));
            form.querySelector('[data-summary-code]').textContent = form.elements.namedItem('Input.Code').value;
            form.querySelector('[data-summary-sections]').textContent = fields.length === 1 ? translate('1 section') : translate('{0} sections', fields.length);
            form.querySelector('[data-summary-weight]').textContent = translate('{0}%', cents / 100);
            const fill = Math.max(0, Math.min(100, cents / 100));
            form.querySelector('[data-weight-ring]').style.setProperty(creating ? '--allocated-weight' : '--weight-fill', creating ? String(fill) : fill + '%');
            form.querySelector('[data-weight-hint]').hidden = cents === 10000;
            const allocation = form.querySelector('[data-allocation]');
            if (allocation) {
                allocation.hidden = fields.length === 0;
                allocation.dataset.state = cents > 10000 ? 'over' : cents === 10000 ? 'complete' : 'partial';
                allocation.querySelector('progress').value = cents / 100;
                allocation.querySelector('[data-allocation-text]').textContent = cents > 10000
                    ? translate('Allocated {0}% · Over by {1}%', cents / 100, (cents - 10000) / 100)
                    : translate('Allocated {0}% · Remaining {1}%', cents / 100, (10000 - cents) / 100);
            }
            const code = form.elements.namedItem('Input.Code').value.trim();
            const name = form.elements.namedItem('Input.Name').value.trim();
            for (const [key, complete] of Object.entries({code: !!code, name: !!name, weights: cents === 10000})) {
                const item = form.querySelector(`[data-template-check="${key}"]`);
                item.dataset.complete = String(complete);
                item.setAttribute('aria-label', translate(complete ? '{0}, complete' : '{0}, incomplete', item.textContent));
            }
            save.forEach(button => {
                button.disabled = cents !== 10000;
                const wrapper = button.closest('[data-save-tooltip]');
                wrapper.title = button.disabled ? form.querySelector('[data-weight-hint]').textContent : '';
                wrapper.tabIndex = button.disabled ? 0 : -1;
                if (button.disabled) wrapper.setAttribute('aria-describedby', form.querySelector('[data-weight-hint]').id);
                else wrapper.removeAttribute('aria-describedby');
            });
            form.querySelector('[data-empty-sections]').hidden = fields.length > 0;
            form.querySelector('.template-section-controls').dataset.empty = String(fields.length === 0);
            const start = form.querySelector('[data-template-start]');
            if (start) start.hidden = fields.length > 0;
            form.querySelector('[data-even-weights]').hidden = fields.length < 2;
        }
        form.addEventListener('input', render);
        new MutationObserver(render).observe(root, {childList: true});
        form.querySelector('[data-even-weights]').addEventListener('click', () => {
            const fields = weights();
            const base = Math.floor(10000 / fields.length);
            const remainder = 10000 % fields.length;
            fields.forEach((input, index) => { input.value = (base + (index < remainder ? 1 : 0)) / 100; });
            render();
        });
        render();
    }

    function initLibrary(form) {
        const search = form.querySelector('[name="Search"]');
        let timer;
        search.addEventListener('input', () => {
            clearTimeout(timer);
            timer = setTimeout(() => { if (form.isConnected) form.requestSubmit(); }, 320);
        });
        const toggle = form.querySelector('.template-view-toggle');
        const grid = form.parentElement.querySelector('.appraisal-template-grid');
        const menus = [...grid.querySelectorAll('.template-card-actions')];
        const closeMenus = except => menus.forEach(menu => { if (menu !== except) menu.open = false; });
        menus.forEach(menu => {
            menu.addEventListener('toggle', () => {
                if (!menu.open) return;
                closeMenus(menu);
                const panel = menu.querySelector('.template-action-popover');
                const trigger = menu.querySelector('summary');
                const bounds = trigger.getBoundingClientRect();
                const height = panel.offsetHeight + 6;
                menu.toggleAttribute('data-open-above', bounds.bottom + height > window.innerHeight && bounds.top > height);
            });
            menu.addEventListener('keydown', event => {
                if (event.key !== 'Escape' || !menu.open) return;
                event.preventDefault();
                menu.open = false;
                menu.querySelector('summary').focus();
            });
        });
        const dismiss = event => {
            if (!grid.isConnected) document.removeEventListener('click', dismiss);
            else closeMenus(event.target.closest('.template-card-actions'));
        };
        document.addEventListener('click', dismiss);

        const setView = view => {
            grid.classList.toggle('is-list', view === 'list');
            toggle.querySelectorAll('button').forEach(button => button.setAttribute('aria-pressed', String(button.dataset.templateView === view)));
        };
        let view = 'cards';
        try { view = sessionStorage.getItem('hrms-appraisal-template-view') === 'list' ? 'list' : 'cards'; } catch {}
        setView(view);
        toggle.hidden = false;
        toggle.addEventListener('click', event => {
            const button = event.target.closest('button');
            if (!button) return;
            setView(button.dataset.templateView);
            try { sessionStorage.setItem('hrms-appraisal-template-view', button.dataset.templateView); } catch {}
        });
    }

    function initCreatePopup(page) {
        const dialog = page.querySelector('[data-appraisal-create-modal]');
        if (!dialog || dialog.dataset.createReady || typeof dialog.showModal !== 'function') return;
        dialog.dataset.createReady = 'true';
        const fromFeedback = page.matches('[data-feedback-detail]');
        const heading = dialog.querySelector('h2');
        const templateNote = dialog.querySelector('#appraisal-template-create-note');
        const content = dialog.querySelector('[data-create-content]');
        const fallback = dialog.querySelector('[data-create-fallback]');
        const requests = new Map();
        let trigger;
        let editorLifetime;
        let revision = 0;
        let dirty = false;
        let editDirty;
        let editBaseline;

        const preloads = ['cycle', 'template'];
        const templateActions = { 'template-revise': '#template-revision', 'template-retire': '#template-retirement' };
        function editorFrom(source, kind) {
            const selectors = {
                cycle: '.add-cycle-editor', 'cycle-edit': '.edit-cycle-editor',
                template: '.create-template-editor', 'template-copy': '.create-template-editor'
            };
            const editor = source.querySelector(selectors[kind] || '.existing-template-editor');
            return templateActions[kind] && !editor?.querySelector(templateActions[kind]) ? null : editor;
        }

        function prepare(link) {
            const kind = link.dataset.appraisalCreate;
            const preload = preloads.includes(kind);
            if (preload && requests.has(kind)) return requests.get(kind);
            const url = new URL(link.href);
            if (kind === 'cycle-edit') url.searchParams.set('CycleEditPopup', '1');
            const request = fetch(url.href, { credentials: 'same-origin', cache: preload ? 'default' : 'no-store' })
                .then(async response => {
                    if (!response.ok) throw new Error('Editor unavailable');
                    const doc = new DOMParser().parseFromString(await response.text(), 'text/html');
                    const editor = editorFrom(doc, kind);
                    if (!editor) throw new Error('Editor missing');
                    return editor;
                })
                .catch(error => { requests.delete(kind); throw error; });
            if (preload) requests.set(kind, request);
            return request;
        }

        function mount(source, validation) {
            editorLifetime?.abort();
            editorLifetime = new AbortController();
            const editor = document.importNode(source, true);
            const kind = trigger.dataset.appraisalCreate;
            const identity = editor.querySelector('[data-edit-cycle-identity]');
            dialog.querySelector('[data-edit-cycle-identity]')?.remove();
            if (identity) {
                identity.hidden = false;
                heading.after(identity);
            }
            const sourceHeading = editor.querySelector('.appraisal-setup-heading');
            if (kind === 'template-detail') heading.textContent = sourceHeading?.querySelector('h2')?.textContent.trim() || heading.textContent;
            if (templateActions[kind]) editor.replaceChildren(editor.querySelector(templateActions[kind]));
            else sourceHeading?.remove();
            const ids = new Map();
            editor.querySelectorAll('[id]').forEach(node => {
                const id = node.id;
                node.id = 'popup-' + id;
                ids.set(id, node.id);
            });
            editor.querySelectorAll('[for], [aria-describedby], [aria-labelledby]').forEach(node => {
                for (const attribute of ['for', 'aria-describedby', 'aria-labelledby']) {
                    if (!node.hasAttribute(attribute)) continue;
                    const value = node.getAttribute(attribute).split(/\s+/).map(id => ids.get(id) || id);
                    node.setAttribute(attribute, value.join(' '));
                }
            });
            const action = new URL(trigger.href);
            action.hash = '';
            if (kind === 'cycle-edit') action.searchParams.set('CycleEditPopup', '1');
            if (kind.startsWith('template-')) action.searchParams.set('TemplatePopup', '1');
            for (const form of editor.querySelectorAll('form')) {
                form.action = action.href;
                form.dataset.smoothSubmit = '';
                form.dataset.appraisalCreateForm = kind;
                form.addEventListener('submit', event => {
                    if (form.dataset.confirm && !window.confirm(form.dataset.confirm)) event.preventDefault();
                });
            }
            content.replaceChildren();
            if (validation?.textContent.trim()) {
                const container = kind === 'cycle-edit' ? editor.querySelector('[data-cycle-body]') || content : content;
                container.prepend(document.importNode(validation, true));
            }
            content.append(editor);
            const editForm = editor.querySelector('[data-edit-cycle-form]');
            if (editForm) editDirty = initEditCycle(editForm, editorLifetime.signal, editBaseline);
            const cycleForm = editor.querySelector('[data-cycle-wizard]');
            if (cycleForm) initCycle(cycleForm, editorLifetime.signal);
            const templateForm = editor.querySelector('[data-template-form]');
            if (templateForm) {
                templateForm.dispatchEvent(new CustomEvent('hrms:template-editor-mounted', { bubbles: true }));
                initBuilder(templateForm);
            }
            editor.addEventListener('input', () => { dirty = true; });
            editor.addEventListener('change', () => { dirty = true; });
            const cancel = editor.querySelector('.appraisal-cycle-back');
            if (kind === 'cycle-edit') cancel?.remove();
            editor.querySelectorAll('.appraisal-cycle-back, .editor-back-link, [data-template-return]')
                .forEach(link => link.setAttribute('data-create-cancel', ''));
            fallback.hidden = true;
        }

        function requestClose() {
            if (dialog.querySelector('[data-smooth-submitting="true"], form[aria-busy="true"]')) return;
            if (!(editDirty ? editDirty() : dirty) || window.confirm(dialog.dataset.discard)) dialog.close();
        }

        dialog.addEventListener('cancel', event => { event.preventDefault(); requestClose(); });
        dialog.addEventListener('close', () => {
            revision++;
            editorLifetime?.abort();
            content.replaceChildren();
            dialog.querySelector('[data-edit-cycle-identity]')?.remove();
            dirty = false;
            editDirty = undefined;
            const returnFocus = trigger?.closest('.template-card-actions')?.querySelector('summary') ?? trigger;
            returnFocus?.focus({ preventScroll: true });
        });
        dialog.addEventListener('click', event => {
            if (event.target.closest('[data-create-close], [data-create-cancel]')) {
                event.preventDefault();
                event.stopPropagation();
                requestClose();
                return;
            }
            if (event.target.closest('[data-add-section], [data-remove-section], [data-section-action]')) dirty = true;
            const link = event.target.closest('.appraisal-setup-editor a[href]');
            if (link?.hasAttribute('data-participant-progress-open') &&
                typeof page.querySelector('[data-participant-progress-dialog]')?.showModal === 'function') return;
            if (link && (editDirty ? editDirty() : dirty) && !event.ctrlKey && !event.metaKey && !event.shiftKey && !event.altKey &&
                !window.confirm(dialog.dataset.discard)) {
                event.preventDefault();
                event.stopPropagation();
            }
        });
        page.addEventListener('hrms:appraisal-create-invalid', event => {
            if (!dialog.open || !trigger) return;
            const editor = editorFrom(event.detail.content, trigger.dataset.appraisalCreate);
            if (!editor) return;
            event.preventDefault();
            requests.delete(trigger.dataset.appraisalCreate);
            dirty = true;
            mount(editor, event.detail.content.querySelector('.appraisal-error'));
            const error = content.querySelector('.appraisal-error');
            if (error) { error.tabIndex = -1; error.focus(); }
        });

        page.addEventListener('click', event => {
            const link = event.target.closest('a[data-appraisal-create]');
            if (!link || event.defaultPrevented || event.button !== 0 ||
                event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
            if (fromFeedback && link.dataset.appraisalCreate !== 'cycle-edit') return;
            event.preventDefault();
            trigger = link;
            editBaseline = new Map();
            const menu = link.closest('.template-card-actions');
            if (menu) menu.open = false;
            dialog.dataset.createKind = link.dataset.appraisalCreate;
            const opening = ++revision;
            const isNewTemplate = link.dataset.appraisalCreate === 'template';
            heading.textContent = isNewTemplate ? heading.dataset.templateTitle : (link.dataset.editorTitle || link.textContent.trim());
            templateNote.hidden = !isNewTemplate;
            if (isNewTemplate) dialog.setAttribute('aria-describedby', templateNote.id);
            else dialog.removeAttribute('aria-describedby');
            fallback.href = link.href;
            fallback.hidden = true;
            const loading = document.createElement('p');
            loading.setAttribute('role', 'status');
            const load = () => {
                loading.textContent = dialog.dataset.loading;
                content.replaceChildren(loading);
                if (link.dataset.appraisalCreate === 'cycle-edit') {
                    const skeleton = document.createElement('div');
                    skeleton.className = 'cycle-edit-skeleton';
                    skeleton.setAttribute('aria-hidden', 'true');
                    skeleton.append(...Array.from({ length: 5 }, () => document.createElement('span')));
                    content.append(skeleton);
                }
                prepare(link).then(editor => {
                    if (dialog.open && opening === revision) mount(editor);
                }).catch(() => {
                    if (!dialog.open || opening !== revision) return;
                    loading.textContent = dialog.dataset.loadError;
                    content.replaceChildren(loading);
                    if (!preloads.includes(link.dataset.appraisalCreate)) {
                        const retry = document.createElement('button');
                        retry.type = 'button';
                        retry.className = 'dashboard-button company-cancel-button cycle-edit-retry';
                        retry.textContent = dialog.dataset.retryLabel;
                        retry.addEventListener('click', load, { once: true });
                        content.append(retry);
                        retry.focus();
                    } else {
                        fallback.hidden = false;
                    }
                });
            };
            dialog.showModal();
            heading.focus();
            load();
        });

        // Warm the creation forms. Edit forms load fresh to pick up their current row versions.
        page.querySelectorAll('a[data-appraisal-create="cycle"], a[data-appraisal-create="template"]').forEach(link => {
            prepare(link).catch(() => {});
        });
        page.querySelector('[data-template-auto-open]')?.click();
    }

    function init() {
        const feedback = document.querySelector('[data-feedback-detail]');
        if (feedback) initCreatePopup(feedback);
        const page = document.querySelector('.appraisal-cycles-page');
        if (!page || page.dataset.setupUiReady) return;
        page.dataset.setupUiReady = 'true';
        const cycle = page.querySelector('[data-cycle-wizard]');
        const template = page.querySelector('[data-template-form]');
        const library = page.querySelector('[data-template-filters]');
        if (cycle) initCycle(cycle);
        if (template) initBuilder(template);
        if (library) initLibrary(library);
        initCreatePopup(page);
        const focusCycleId = new URLSearchParams(location.search).get('FocusCycleId');
        if (/^\d+$/.test(focusCycleId || '')) {
            const dialog = page.querySelector(`#cycle-roadmap-${focusCycleId}`);
            if (typeof dialog?.showModal === 'function' && !dialog.open) {
                const link = page.querySelector(`[data-cycle-drawer="cycle-roadmap-${focusCycleId}"]`);
                if (link) {
                    link.click();
                } else {
                    dialog.showModal();
                    dialog.querySelector('h2')?.focus();
                }
            }
        }
    }
    document.addEventListener('hrms:page-ready', init);
    init();
})();
