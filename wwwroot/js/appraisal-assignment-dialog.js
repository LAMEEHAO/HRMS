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

    if (!document.body.dataset.assignmentDialogReady) {
        document.body.dataset.assignmentDialogReady = 'true';
        document.addEventListener('click', event => {
            const trigger = event.target.closest('[data-assignment-open]');
            if (!trigger || event.defaultPrevented || event.button !== 0 ||
                event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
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
