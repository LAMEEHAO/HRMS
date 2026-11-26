(() => {
    const initialize = () => {
        const root = document.querySelector('[data-task-calendar]:not([data-initialized])');
        if (!root) return;
        root.dataset.initialized = 'true';
        const filters = root.querySelector('[data-task-calendar-filters]');
        filters?.addEventListener('change', event => {
            if (event.target.matches('select')) filters.requestSubmit();
        });
        root.querySelectorAll('[data-task-more], .task-score-info').forEach(button => {
            const panel = document.getElementById(button.getAttribute('popovertarget'));
            panel?.addEventListener('beforetoggle', event => {
                if (event.newState !== 'open') return;
                const rect = button.getBoundingClientRect();
                const width = Math.min(panel.classList.contains('task-formula-popover') ? 340 : 250, innerWidth - 24);
                panel.style.width = width + 'px';
                panel.style.left = Math.max(12, Math.min(rect.left, innerWidth - width - 12)) + 'px';
                panel.style.top = Math.min(rect.bottom + 5, innerHeight - 100) + 'px';
                panel.style.maxHeight = Math.max(80, innerHeight - Math.min(rect.bottom + 5, innerHeight - 100) - 12) + 'px';
            });
        });
        let dragged;
        const reschedule = root.querySelector('[data-task-reschedule]');
        root.addEventListener('dragstart', event => {
            const item = event.target.closest('[data-personal-task]');
            if (!item || !event.dataTransfer) return;
            dragged = item;
            event.dataTransfer.setData('text/plain', item.dataset.personalTask);
            event.dataTransfer.effectAllowed = 'move';
        });
        root.addEventListener('dragover', event => {
            const day = event.target.closest('[data-task-day]');
            if (!day || !dragged) return;
            event.preventDefault();
            day.classList.add('is-drop-target');
        });
        root.addEventListener('dragleave', event => {
            const day = event.target.closest('[data-task-day]');
            if (day && !day.contains(event.relatedTarget)) day.classList.remove('is-drop-target');
        });
        root.addEventListener('dragend', () => {
            dragged = null;
            root.querySelectorAll('.is-drop-target').forEach(day => day.classList.remove('is-drop-target'));
        });
        root.addEventListener('drop', event => {
            const day = event.target.closest('[data-task-day]');
            if (!day || !dragged || !reschedule) return;
            event.preventDefault();
            day.classList.remove('is-drop-target');
            if (dragged.closest('[data-task-day]') === day) return;
            reschedule.elements.namedItem('Input.Id').value = dragged.dataset.personalTask;
            reschedule.elements.namedItem('Input.Version').value = dragged.dataset.taskVersion;
            reschedule.elements.namedItem('Input.DueDate').value = day.dataset.taskDay;
            reschedule.requestSubmit();
        });
        root.addEventListener('change', event => {
            if (event.target.matches('[data-task-complete]') && event.target.checked)
                event.target.form.requestSubmit();
        });

        const create = root.querySelector('[data-task-create]');
        const cycle = create?.elements.namedItem('Input.CycleId');
        const assignees = create?.elements.namedItem('Input.Assignees');
        const goals = create?.elements.namedItem('Input.GoalId');
        const filterGoals = () => {
            const staff = [...assignees.selectedOptions];
            for (const option of goals.options) {
                if (!option.value) continue;
                option.hidden = option.disabled = option.dataset.cycle !== cycle.value
                    || (option.dataset.employee && (staff.length !== 1 || staff[0].value !== option.dataset.employee));
                if (option.disabled && option.selected) goals.value = '';
            }
        };
        if (goals) {
            cycle.addEventListener('change', filterGoals);
            assignees.addEventListener('change', filterGoals);
            filterGoals();
        }

        if (create) {
            const start = create.elements.namedItem('Input.StartDate');
            const due = create.elements.namedItem('Input.DueDate');
            const updateDueMinimum = () => { due.min = start.value; };
            start.addEventListener('input', updateDueMinimum);
            updateDueMinimum();
        }

        const dialog = root.querySelector('[data-task-preview-dialog]');
        if (!dialog) return;
        const content = dialog.querySelector('[data-task-preview-content]');
        const loading = dialog.querySelector('[data-task-preview-loading]');
        const error = dialog.querySelector('[data-task-preview-error]');
        let preview, objectUrl;
        dialog.addEventListener('close', () => {
            preview?.abort();
            if (objectUrl) URL.revokeObjectURL(objectUrl);
            objectUrl = null;
            content.replaceChildren();
        });
        root.addEventListener('click', async event => {
            const button = event.target.closest('[data-task-preview]');
            if (!button) return;
            preview = new AbortController();
            const { signal } = preview;
            loading.hidden = false;
            error.hidden = true;
            dialog.showModal();
            try {
                const response = await fetch(button.dataset.taskPreview, { signal });
                if (!response.ok || response.redirected) throw new Error();
                const data = new Uint8Array(await response.arrayBuffer());
                if (signal.aborted) return;
                const startsWith = signature => signature.every((value, index) => data[index] === value);
                const type = startsWith([137, 80, 78, 71, 13, 10, 26, 10]) ? 'image/png'
                    : startsWith([255, 216, 255]) ? 'image/jpeg'
                    : startsWith([71, 73, 70, 56]) ? 'image/gif'
                    : startsWith([82, 73, 70, 70]) && String.fromCharCode(...data.slice(8,12)) === 'WEBP' ? 'image/webp'
                    : null;
                if (type) {
                    objectUrl = URL.createObjectURL(new Blob([data], { type }));
                    const image = new Image();
                    image.alt = button.parentElement.querySelector('a').textContent;
                    image.src = objectUrl;
                    content.append(image);
                    await image.decode();
                } else if (button.parentElement.querySelector('a').textContent.trim().toLowerCase().endsWith('.txt') && data.length <= 256000) {
                    const text = document.createElement('pre');
                    text.textContent = new TextDecoder('utf-8', { fatal: true }).decode(data);
                    content.append(text);
                } else throw new Error();
            } catch {
                if (!signal.aborted) {
                    content.replaceChildren();
                    error.hidden = false;
                }
            } finally {
                if (!signal.aborted) loading.hidden = true;
            }
        });
    };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', initialize);
    else initialize();
    document.addEventListener('hrms:page-ready', initialize);
})();
