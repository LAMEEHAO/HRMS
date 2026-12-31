(() => {
    const initialize = dialog => {
        const form = dialog.querySelector('[data-assignment-form]');
        const find = key => form.querySelector(`[data-assignment-${key}]`);
        const steps = [...form.querySelectorAll('[data-assignment-step]')];
        const edits = [...form.querySelectorAll('[data-assignment-edit]')];
        const rows = [...form.querySelectorAll('[data-assignment-employee]')];
        const cycle = find('cycle');
        const reviewer = find('reviewer');
        const finalizer = find('finalizer');
        const error = find('error');
        let current = 0;
        let trigger;

        const selected = () => rows.filter(row => row.querySelector('input').checked);
        const filterEmployees = () => {
            let available = 0;
            rows.forEach(row => {
                const excluded = row.dataset.assignedCycles.split(',').includes(cycle.value);
                const input = row.querySelector('input');
                row.hidden = input.disabled = excluded;
                if (excluded) input.checked = false;
                else available++;
            });
            find('version').value = cycle.selectedOptions[0]?.dataset.version ?? '';
            find('no-employees').hidden = available !== 0;
        };
        const validate = index => {
            error.textContent = '';
            if (index === 0) return cycle.reportValidity();
            const employees = selected();
            if (index === 1) {
                if (employees.length > 0 && employees.length <= 100) return true;
                error.textContent = form.dataset.employeeError;
                return false;
            }
            if (!reviewer.reportValidity()) return false;
            const employeeIds = employees.map(row => row.querySelector('input').value);
            if (employeeIds.includes(reviewer.value)) {
                error.textContent = form.dataset.reviewerError;
                reviewer.focus();
                return false;
            }
            if (finalizer.value && (finalizer.value === reviewer.value || employeeIds.includes(finalizer.value))) {
                error.textContent = form.dataset.finalizerError;
                finalizer.focus();
                return false;
            }
            return true;
        };
        const render = (index, focus = true) => {
            current = index;
            steps.forEach((step, i) => {
                step.hidden = i !== index;
                const marker = edits[i].parentElement;
                if (i === index) marker.setAttribute('aria-current', 'step');
                else marker.removeAttribute('aria-current');
                edits[i].disabled = i >= index;
                marker.classList.toggle('is-complete', i < index);
            });
            error.textContent = '';
            find('back').hidden = index === 0;
            find('next').hidden = index === steps.length - 1;
            find('submit').hidden = index !== steps.length - 1;
            if (index === steps.length - 1) {
                find('summary-cycle').textContent = cycle.selectedOptions[0].textContent;
                find('summary-reviewer').textContent = reviewer.selectedOptions[0].textContent;
                find('summary-finalizer').textContent = finalizer.selectedOptions[0].textContent;
                const names = selected().map(row => {
                    const name = document.createElement('li');
                    name.textContent = row.querySelector('[data-employee-name]').textContent;
                    return name;
                });
                find('summary-employees').replaceChildren(...names);
            }
            if (focus) steps[index].querySelector('legend').focus();
        };
        find('close').addEventListener('click', () => dialog.close());
        dialog.addEventListener('close', () => {
            if (trigger?.isConnected) trigger.focus();
        });
        cycle.addEventListener('change', filterEmployees);
        find('back').addEventListener('click', () => render(current - 1));
        find('next').addEventListener('click', () => {
            if (validate(current)) render(current + 1);
        });
        edits.forEach(edit => edit.addEventListener('click', () => render(Number(edit.dataset.assignmentEdit))));
        form.addEventListener('submit', event => {
            if (current < steps.length - 1) {
                event.preventDefault();
                if (validate(current)) render(current + 1);
                return;
            }
            find('submit').disabled = true;
        });
        dialog.openAssignment = source => {
            if (dialog.open) return;
            trigger = source;
            if (source) {
                form.reset();
                const cycleId = source.dataset.assignmentCycleId;
                if ([...cycle.options].some(option => option.value === cycleId)) cycle.value = cycleId;
            }
            filterEmployees();
            render(0, false);
            dialog.showModal();
            cycle.focus();
        };
    };

    function initializeManagement(dialog) {
        const body = dialog.querySelector('[data-management-body]');
        const title = dialog.querySelector('h2');
        let trigger;
        let currentUrl;
        let controller;
        let saving = false;

        const notice = (text, role = 'status') => {
            const message = document.createElement('p');
            message.className = 'assignment-management-notice';
            message.setAttribute('role', role);
            message.textContent = text;
            return message;
        };

        async function load(url, formData, submitter) {
            controller?.abort();
            const request = new AbortController();
            controller = request;
            saving = Boolean(formData);
            body.setAttribute('aria-busy', 'true');
            if (submitter) submitter.disabled = true;
            if (!saving) body.replaceChildren(notice(dialog.dataset.loading));

            try {
                const response = await fetch(url, {
                    method: saving ? 'POST' : 'GET',
                    body: formData,
                    credentials: 'same-origin',
                    cache: 'no-store',
                    signal: request.signal
                });
                if (!response.ok) throw new Error('Assignment request failed');
                const page = new DOMParser().parseFromString(await response.text(), 'text/html');
                if (!dialog.open || request.signal.aborted) return;
                const source = page.querySelector('[data-assignment-management-content]');
                if (!source) throw new Error('Missing assignment content');
                const panel = document.importNode(source, true);
                for (const element of panel.querySelectorAll('[id]')) element.id = 'manage-popup-' + element.id;
                for (const attribute of ['for', 'aria-controls', 'aria-labelledby', 'aria-describedby', 'popovertarget', 'data-cycle-open', 'data-dialog']) {
                    for (const element of panel.querySelectorAll('[' + attribute + ']')) {
                        const target = element.getAttribute(attribute);
                        if (target) element.setAttribute(attribute, target.split(/\s+/).map(id => 'manage-popup-' + id).join(' '));
                    }
                }
                currentUrl = new URL(response.url || url, location.href);
                currentUrl.searchParams.set('ManageAssignmentsPopup', new URL(url, location.href).searchParams.get('ManageAssignmentsPopup'));
                body.replaceChildren(panel);
                const serverMessage = page.querySelector('[data-appraisal-message], .appraisal-error');
                if (serverMessage?.textContent.trim() && !panel.querySelector('[data-cycle-reopen="true"]')) {
                    panel.prepend(notice(serverMessage.textContent.trim(), serverMessage.matches('.appraisal-error') ? 'alert' : 'status'));
                }
                body.scrollTop = 0;
                panel.querySelector('[data-management-cycle-form] select')?.focus();
                panel.dispatchEvent(new CustomEvent('hrms:assignment-management-ready', { bubbles: true }));
            } catch {
                if (request.signal.aborted || !dialog.open) return;
                const error = notice(saving ? dialog.dataset.saveError : dialog.dataset.loadError, 'alert');
                if (saving) submitter.closest('form').prepend(error);
                else {
                    const retry = document.createElement('button');
                    retry.type = 'button';
                    retry.className = 'dashboard-button company-cancel-button';
                    retry.textContent = dialog.dataset.retry;
                    retry.addEventListener('click', () => load(url));
                    body.replaceChildren(error, retry);
                    retry.focus();
                }
            } finally {
                if (controller === request) {
                    saving = false;
                    body.removeAttribute('aria-busy');
                    if (submitter?.isConnected) submitter.disabled = false;
                }
            }
        }

        dialog.openManagement = source => {
            trigger = source;
            const url = new URL(source.href);
            const cycle = source.closest('[data-assignment-dialog]')?.querySelector('[data-assignment-cycle]')?.value;
            if (cycle) url.searchParams.set('Id', cycle);
            url.searchParams.set('ManageAssignmentsPopup', source.dataset.manageAssignments === 'assign' ? 'assign' : '1');
            title.textContent = source.textContent.trim();
            dialog.showModal();
            title.focus();
            load(url);
        };
        body.addEventListener('submit', event => {
            const form = event.target;
            if (event.defaultPrevented) return;
            if (form.matches('[data-management-cycle-form]')) {
                event.preventDefault();
                if (saving) return;
                const url = new URL(currentUrl);
                url.searchParams.set('Id', new FormData(form).get('Id'));
                load(url);
            } else if (form.matches('[data-cycle-action], [data-management-assign-form]')) {
                event.preventDefault();
                if (saving || !event.submitter || form.dataset.confirm && !window.confirm(form.dataset.confirm)) return;
                form.querySelector('.assignment-management-notice')?.remove();
                load(currentUrl, new FormData(form, event.submitter), event.submitter);
            }
        });
        dialog.querySelector('[data-management-close]').addEventListener('click', () => {
            if (!saving) dialog.close();
        });
        dialog.addEventListener('cancel', event => {
            if (saving) event.preventDefault();
        });
        dialog.addEventListener('close', () => {
            controller?.abort();
            body.replaceChildren();
            trigger?.focus({ preventScroll: true });
        });
    }

    function initializeCycleAssignment(panel, opener) {
        const content = panel.querySelector('[data-cycle-assignment-body]');
        const url = panel.dataset.assignmentUrl;
        const drawer = panel.parentElement.closest('dialog');
        const heading = panel.querySelector('h2');
        const close = panel.querySelector('[data-create-close]');
        let busy = false;
        let confirmed = false;

        function notice(text, role) {
            const message = document.createElement('p');
            message.className = 'assignment-management-notice';
            message.setAttribute('role', role);
            message.textContent = text;
            return message;
        }

        async function load(formData, submitter) {
            if (busy) return;
            busy = true;
            content.setAttribute('aria-busy', 'true');
            if (submitter) submitter.disabled = true;
            if (!formData) content.replaceChildren(notice(panel.dataset.loading, 'status'));
            try {
                const response = await fetch(url, {
                    method: formData ? 'POST' : 'GET',
                    body: formData,
                    credentials: 'same-origin',
                    cache: 'no-store'
                });
                if (!response.ok) throw new Error('Assignment request failed');
                const page = new DOMParser().parseFromString(await response.text(), 'text/html');
                const section = page.querySelector('.assignment-management-form-section');
                if (!panel.isConnected) return;
                if (!section) throw new Error('Assignment form unavailable');

                const form = document.importNode(section, true);
                // Keep the form's label relationships unique when several cycle drawers are on the page.
                form.querySelector('h2')?.remove();
                const prefix = panel.id + '-';
                const ids = new Map([...form.querySelectorAll('[id]')].map(element => {
                    const id = element.id;
                    element.id = prefix + id;
                    return [id, element.id];
                }));
                for (const attribute of ['for', 'aria-labelledby', 'aria-describedby'])
                    form.querySelectorAll('[' + attribute + ']').forEach(element =>
                        element.setAttribute(attribute, element.getAttribute(attribute).split(/\s+/).map(id => ids.get(id) || id).join(' ')));

                const error = page.querySelector('.appraisal-error')?.textContent.trim();
                const success = formData && response.redirected && page.querySelector('[data-appraisal-message]')?.textContent.trim();
                content.replaceChildren(form);
                if (success) {
                    const count = page.querySelectorAll('[data-cycle-participants] [data-cycle-row]').length;
                    if (count > 0) {
                        const counter = drawer.querySelector('[data-cycle-inline-participant-count]');
                        const progress = drawer.querySelector('[data-cycle-inline-progress]');
                        const meter = drawer.querySelector('[data-cycle-inline-meter]');
                        const empty = drawer.querySelector('[data-cycle-inline-empty]');
                        const progressLink = drawer.querySelector('[data-participant-progress-open]');
                        if (counter) counter.textContent = count;
                        if (progress) progress.textContent = progress.dataset.cycleInlineProgress.replace('{count}', count);
                        if (meter) meter.max = count;
                        if (empty) empty.hidden = true;
                        if (progressLink) progressLink.hidden = false;
                    }
                }
                if (error || success) {
                    const message = notice(error || success, error ? 'alert' : 'status');
                    content.prepend(message);
                    if (panel.open) {
                        message.tabIndex = -1;
                        message.focus();
                    }
                }
            } catch {
                if (!panel.isConnected) return;
                const message = notice(formData ? panel.dataset.saveError : panel.dataset.loadError, 'alert');
                if (formData) content.prepend(message);
                else {
                    const retry = document.createElement('button');
                    retry.type = 'button';
                    retry.className = 'dashboard-button company-cancel-button';
                    retry.textContent = panel.dataset.retry;
                    retry.addEventListener('click', () => load(), { once: true });
                    content.replaceChildren(message, retry);
                }
            } finally {
                busy = false;
                content.removeAttribute('aria-busy');
                if (submitter?.isConnected) submitter.disabled = false;
            }
        }

        panel.addEventListener('submit', event => {
            const form = event.target;
            if (!form.matches('[data-management-assign-form]')) return;
            event.preventDefault();
            const submitter = event.submitter;
            if (busy || !submitter) return;
            content.querySelector('.assignment-management-notice:not([data-inline-assignment-confirmation])')?.remove();
            if (form.dataset.confirm && !confirmed) {
                form.querySelector('[data-inline-assignment-confirmation]')?.remove();
                const confirmation = document.createElement('div');
                confirmation.className = 'assignment-management-notice';
                confirmation.dataset.inlineAssignmentConfirmation = '';
                const text = document.createElement('p');
                text.textContent = form.dataset.confirm;
                const actions = document.createElement('div');
                actions.className = 'appraisal-actions';
                const cancel = document.createElement('button');
                cancel.type = 'button';
                cancel.className = 'dashboard-button company-cancel-button';
                cancel.textContent = panel.dataset.cancel;
                const approve = document.createElement('button');
                approve.type = 'button';
                approve.className = 'dashboard-button company-primary-button';
                approve.textContent = submitter.textContent.trim();
                cancel.addEventListener('click', () => {
                    confirmation.remove();
                    submitter.focus();
                });
                approve.addEventListener('click', () => {
                    confirmation.remove();
                    confirmed = true;
                    try { form.requestSubmit(submitter); }
                    finally { confirmed = false; }
                });
                actions.append(cancel, approve);
                confirmation.append(text, actions);
                submitter.after(confirmation);
                cancel.focus();
                return;
            }
            load(new FormData(form, submitter), submitter);
        });
        close.addEventListener('click', () => {
            if (!busy || !content.querySelector('form')) panel.close();
        });
        panel.addEventListener('cancel', event => {
            if (busy && content.querySelector('form')) event.preventDefault();
        });
        panel.addEventListener('close', () => {
            content.querySelector('[data-inline-assignment-confirmation]')?.remove();
            opener.focus({ preventScroll: true });
        });
        panel.openCycleAssignment = () => {
            panel.showModal();
            heading.focus({ preventScroll: true });
            if (!content.hasChildNodes()) load();
        };
    }

    if (!document.body.dataset.assignmentDialogReady) {
        document.body.dataset.assignmentDialogReady = 'true';
        document.addEventListener('click', event => {
            const trigger = event.target.closest('[data-assignment-open], [data-manage-assignments], [data-cycle-assignment-open]');
            if (!trigger || event.defaultPrevented || event.button !== 0 ||
                event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
            if (trigger.hasAttribute('data-cycle-assignment-open')) {
                const panel = document.getElementById(trigger.getAttribute('aria-controls'));
                if (!panel?.showModal || panel.open) return;
                event.preventDefault();
                if (!panel.openCycleAssignment) initializeCycleAssignment(panel, trigger);
                panel.openCycleAssignment();
                return;
            }
            if (trigger.hasAttribute('data-manage-assignments')) {
                const management = document.querySelector('[data-assignment-management-dialog]');
                if (!management?.showModal || management.open) return;
                event.preventDefault();
                if (!management.openManagement) initializeManagement(management);
                management.openManagement(trigger);
                return;
            }
            const dialog = document.querySelector('[data-assignment-dialog]');
            if (!dialog) return;
            event.preventDefault();
            if (!dialog.openAssignment) initialize(dialog);
            dialog.openAssignment(trigger);
        });
    }

    const initial = document.querySelector('[data-assignment-dialog][data-assignment-auto="true"]');
    if (initial && !initial.openAssignment) {
        initialize(initial);
        initial.openAssignment();
    }
})();
