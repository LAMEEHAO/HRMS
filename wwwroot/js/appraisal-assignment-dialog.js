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

    if (!document.body.dataset.assignmentDialogReady) {
        document.body.dataset.assignmentDialogReady = 'true';
        document.addEventListener('click', event => {
            const trigger = event.target.closest('[data-assignment-open], [data-manage-assignments]');
            if (!trigger || event.defaultPrevented || event.button !== 0 ||
                event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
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
