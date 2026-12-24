(() => {
    if (window.hrmsFeedbackDetail) { window.hrmsFeedbackDetail(); return; }

    function attach() {
        const root = document.querySelector('[data-feedback-detail]');
        if (!root || root.dataset.detailAttached) return;
        root.dataset.detailAttached = 'true';
        const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)');
        const controls = root.querySelector('[data-detail-controls]');
        const stats = [...root.querySelectorAll('[data-detail-stat]')];
        const tabs = root.querySelector('.detail-tabs');
        const dialogs = new WeakMap();
        const cycleLink = root.querySelector('[data-feedback-cycle-preview]');
        const cycleError = root.querySelector('[data-feedback-cycle-error]');

        if (cycleLink && typeof HTMLDialogElement.prototype.showModal === 'function') {
            cycleLink.addEventListener('click', async event => {
                if (event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
                event.preventDefault();
                if (cycleLink.hasAttribute('aria-busy')) return;
                cycleError.hidden = true;
                cycleLink.setAttribute('aria-busy', 'true');
                try {
                    const response = await fetch(cycleLink.dataset.feedbackCyclePreview, { credentials: 'same-origin' });
                    if (!response.ok) throw new Error('Cycle preview unavailable');
                    const content = new DOMParser().parseFromString(await response.text(), 'text/html');
                    const preview = content.querySelector('dialog.cycle-detail-dialog');
                    if (!preview) throw new Error('Missing cycle dialog');
                    if (!root.isConnected) return;
                    const dialog = document.importNode(preview, true);
                    root.append(dialog);
                    window.hrmsCycleDrawer?.attach(dialog);
                    dialog.addEventListener('click', event => {
                        if (event.target.closest('[data-close-cycle-drawer]')) dialog.close();
                    });
                    dialog.addEventListener('close', () => {
                        dialog.remove();
                        cycleLink.focus({ preventScroll: true });
                    }, { once: true });
                    dialog.showModal();
                    dialog.querySelector('h2')?.focus({ preventScroll: true });
                } catch {
                    cycleError.hidden = false;
                } finally {
                    cycleLink.removeAttribute('aria-busy');
                }
            });
        }

        root.addEventListener('hrms:cycle-edit-saved', event => {
            const editor = event.target.closest('[data-appraisal-create-modal][open]');
            const preview = root.querySelector('.cycle-detail-dialog[open]');
            if (!editor || !preview) return;

            event.preventDefault();
            const savedPage = event.detail.content;
            const cycleId = event.target.elements.namedItem('Input.Id')?.value;
            const updated = savedPage.querySelector(`#cycle-roadmap-${CSS.escape(cycleId || '')}.cycle-detail-dialog`);
            editor.close();
            if (updated) {
                preview.setAttribute('aria-labelledby', updated.getAttribute('aria-labelledby'));
                preview.replaceChildren(...Array.from(updated.childNodes, node => document.importNode(node, true)));
                window.hrmsCycleDrawer?.attach(preview);
                preview.querySelector('h2')?.focus({ preventScroll: true });
            } else {
                preview.close();
            }
            const message = savedPage.querySelector('[data-appraisal-message][data-toast]')?.textContent.trim();
            if (message) window.hrmsToast?.show({ message, type: 'success' });
        });

        function show(dialog, opener) {
            if (!dialog || dialog.open) return;
            dialogs.set(dialog, opener);
            dialog.showModal();
        }
        root.querySelectorAll('dialog').forEach(dialog => dialog.addEventListener('close', () => {
            const opener = dialogs.get(dialog);
            if (opener) opener.focus({ preventScroll: true });
            dialogs.delete(dialog);
        }));

        const formatter = new Intl.NumberFormat(document.documentElement.lang || undefined);
        if (!reducedMotion.matches) {
            const start = performance.now();
            const numbers = stats.map(stat => ({
                element: stat.querySelector('[data-detail-number]'),
                target: Number(stat.dataset.count)
            }));
            numbers.forEach(({ element }) => { element.textContent = formatter.format(0); });
            const tick = now => {
                if (!root.isConnected) return;
                const progress = Math.max(0, Math.min(1, (now - start) / 340));
                numbers.forEach(({ element, target }) => {
                    element.textContent = formatter.format(Math.round(target * (1 - (1 - progress) ** 3)));
                });
                if (progress < 1) requestAnimationFrame(tick);
            };
            requestAnimationFrame(tick);
        }

        const tabLinks = [...tabs.querySelectorAll('a')];
        tabLinks.forEach((link, index) => link.addEventListener('click', event => {
            if (!event.metaKey && !event.ctrlKey && !event.shiftKey && !event.altKey)
                tabs.style.setProperty('--detail-tab', index);
        }));

        const groups = [...root.querySelectorAll('[data-detail-group]')].map(element => ({
            element,
            title: element.querySelector('[data-detail-group-header]'),
            rows: [...element.querySelectorAll('[data-detail-row]')]
        }));
        const rows = groups.flatMap(group => group.rows);
        const pageSize = 12;
        const table = root.querySelector('[data-detail-table]');
        const search = root.querySelector('[data-detail-search]');
        const status = root.querySelector('[data-detail-status]');
        const perspective = root.querySelector('[data-detail-perspective]');
        const empty = root.querySelector('[data-detail-empty]');
        const pagination = root.querySelector('[data-detail-pagination]');
        const results = root.querySelector('[data-detail-results]');
        const selectAll = root.querySelector('[data-detail-select-all]');
        const selectedButton = root.querySelector('[data-detail-remind="selected"]');
        let page = 0;
        let tableTransition;
        const visibleChecks = () => rows.filter(row => !row.hidden)
            .map(row => row.querySelector('[data-detail-check]')).filter(Boolean);

        function updateSelection() {
            if (!selectAll) return;
            const checks = visibleChecks();
            const checked = checks.filter(check => check.checked).length;
            selectAll.disabled = !checks.length;
            selectAll.checked = checked > 0 && checked === checks.length;
            selectAll.indeterminate = checked > 0 && checked < checks.length;
            selectedButton.disabled = checked === 0;
        }

        function render(animate = false) {
            const terms = search.value.trim().toLocaleLowerCase().split(/\s+/).filter(Boolean);
            const matches = rows.filter(({ dataset }) => (!status.value || status.value === dataset.state) &&
                (!perspective.value || perspective.value === dataset.perspective) &&
                terms.every(term => dataset.search.toLocaleLowerCase().includes(term)));
            const start = page * pageSize;
            const visible = new Set(matches.slice(start, start + pageSize));
            groups.forEach(group => {
                const count = group.rows.filter(row => visible.has(row)).length;
                const toggle = group.title?.querySelector('[data-detail-group-toggle]');
                group.element.hidden = count === 0;
                if (toggle) {
                    group.title.hidden = !count;
                    toggle.querySelector('[data-detail-group-count]').textContent = formatter.format(count);
                }
                group.rows.forEach(row => {
                    row.hidden = !visible.has(row) || toggle?.getAttribute('aria-expanded') === 'false';
                    if (row.hidden) {
                        const check = row.querySelector('[data-detail-check]');
                        if (check) check.checked = false;
                    }
                });
            });
            stats.forEach(stat => stat.setAttribute('aria-pressed', String(stat.dataset.detailStat === status.value)));
            table.hidden = !matches.length;
            empty.hidden = Boolean(matches.length);
            pagination.hidden = matches.length <= pageSize;
            results.textContent = results.dataset.format.replace('{0}', formatter.format(start + 1))
                .replace('{1}', formatter.format(start + visible.size)).replace('{2}', formatter.format(matches.length));
            pagination.querySelector('[data-detail-page="-1"]').disabled = page === 0;
            pagination.querySelector('[data-detail-page="1"]').disabled = start + visible.size >= matches.length;
            updateSelection();
            tableTransition?.cancel();
            if (animate && !reducedMotion.matches) {
                tableTransition = (matches.length ? table : empty).animate([{ opacity: .55 }, { opacity: 1 }], {
                    duration: 180, easing: 'ease-out'
                });
            }
        }

        function filter() {
            page = 0;
            rows.forEach(row => {
                const check = row.querySelector('[data-detail-check]');
                if (check) check.checked = false;
            });
            render(true);
        }

        stats.forEach(stat => stat.addEventListener('click', () => {
            const value = stat.dataset.detailStat;
            if (!controls) {
                const destination = new URL(stat.dataset.assignmentsUrl, location.href);
                destination.searchParams.set('StatusFilter', value);
                location.assign(destination);
                return;
            }
            status.value = status.value === value ? '' : value;
            filter();
        }));

        if (controls) {
            controls.hidden = false;
            const requested = new URLSearchParams(location.search).get('StatusFilter');
            if ([...status.options].some(option => option.value === requested)) status.value = requested;
            search.addEventListener('input', filter);
            status.addEventListener('change', filter);
            perspective.addEventListener('change', filter);
            root.querySelector('[data-detail-reset]')?.addEventListener('click', () => {
                search.value = status.value = perspective.value = '';
                filter();
                search.focus();
            });
            pagination.querySelectorAll('[data-detail-page]').forEach(button => button.addEventListener('click', () => {
                page += Number(button.dataset.detailPage);
                render(true);
                if (button.disabled) pagination.querySelector('button:not(:disabled)')?.focus();
            }));
            groups.forEach(group => group.title?.querySelector('button').addEventListener('click', event => {
                const button = event.currentTarget;
                button.setAttribute('aria-expanded', String(button.getAttribute('aria-expanded') !== 'true'));
                render();
            }));
            selectAll?.addEventListener('change', () => {
                visibleChecks().forEach(check => { check.checked = selectAll.checked; });
                updateSelection();
            });
            table.addEventListener('change', event => {
                if (event.target.matches('[data-detail-check]')) updateSelection();
            });
            render();
        }

        const reminder = root.querySelector('[data-detail-reminder-dialog]');
        const reassign = root.querySelector('[data-detail-reassign-dialog]');
        const response = root.querySelector('[data-detail-response-dialog]');
        let responseUrl;
        let request;

        async function loadResponse() {
            request?.abort();
            const controller = new AbortController();
            request = controller;
            const body = response.querySelector('[data-detail-response-body]');
            const display = content => body.replaceChildren(content);
            body.setAttribute('aria-busy', 'true');
            display(response.querySelector('[data-detail-loading]').content.cloneNode(true));
            body.scrollTop = 0;
            try {
                const result = await fetch(responseUrl, { credentials: 'same-origin', signal: controller.signal });
                if (!result.ok) throw new Error('Response unavailable');
                const html = new DOMParser().parseFromString(await result.text(), 'text/html');
                const details = html.querySelector('[data-detail-response-content]');
                if (!details) throw new Error('Response unavailable');
                if (!controller.signal.aborted) display(details);
            } catch {
                if (!controller.signal.aborted) display(response.querySelector('[data-detail-error]').content.cloneNode(true));
            } finally {
                if (!controller.signal.aborted) body.setAttribute('aria-busy', 'false');
            }
        }
        response?.addEventListener('close', () => {
            request?.abort();
            response.querySelector('[data-detail-response-body]').replaceChildren();
        });

        root.addEventListener('click', event => {
            const button = event.target.closest('button');
            if (!button) return;
            const menu = button.closest('.detail-menu');
            if (menu && button.type !== "submit") menu.open = false;
            const opener = menu?.querySelector('summary') ?? button;
            if (button.hasAttribute('data-detail-response')) {
                responseUrl = button.dataset.detailResponse;
                show(response, opener);
                void loadResponse();
            } else if (button.hasAttribute('data-detail-retry')) {
                response.querySelector('[data-feedback-close]').focus();
                void loadResponse();
            } else if (button.hasAttribute('data-detail-remind')) {
                const choice = button.dataset.detailRemind;
                const values = choice === 'all' ? [] : choice === 'selected'
                    ? visibleChecks().filter(check => check.checked).map(check => check.value) : [choice];
                const form = reminder.querySelector('form');
                form.elements['Input.AllPending'].value = String(choice === 'all');
                const ids = values.map(value => {
                    const input = document.createElement('input');
                    input.type = 'hidden';
                    input.name = 'Input.AssignmentIds';
                    input.value = value;
                    return input;
                });
                form.querySelector('[data-detail-reminder-ids]').replaceChildren(...ids);
                const description = form.querySelector('[data-detail-reminder-description]');
                description.textContent = choice === 'all' ? description.dataset.all
                    : description.dataset.selected.replace('{0}', formatter.format(values.length));
                show(reminder, opener);
            } else if (button.hasAttribute('data-detail-reassign')) {
                const { reviewee, reviewer, perspective: relation } = button.closest('[data-detail-row]').dataset;
                const form = reassign.querySelector('form');
                const picker = form.elements['Input.Reviewer'];
                const assigned = new Set(rows.filter(row => row.dataset.reviewee === reviewee).map(row => row.dataset.reviewer));
                form.elements['Input.Employee'].value = reviewee;
                form.elements['Input.PreviousReviewer'].value = reviewer;
                picker.value = '';
                [...picker.options].filter(option => option.value).forEach(option => {
                    option.hidden = option.disabled = option.value === reviewee || assigned.has(option.value) ||
                        (relation === 'PEER' && (!button.dataset.manager || button.dataset.manager !== option.dataset.manager));
                });
                const available = [...picker.options].some(option => option.value && !option.disabled);
                form.querySelector('[data-detail-no-reviewers]').hidden = available;
                form.querySelector('button[type="submit"]').disabled = !available;
                show(reassign, opener);
            }
        });
        root.addEventListener('focusout', event => {
            const menu = event.target.closest('.detail-menu[open]');
            if (menu && event.relatedTarget && !menu.contains(event.relatedTarget)) menu.open = false;
        });
        root.addEventListener('keydown', event => {
            const menu = event.target.closest('.detail-menu[open]');
            if (menu && event.key === 'Escape') {
                menu.open = false;
                menu.querySelector('summary').focus();
            }
        });
    }

    document.addEventListener('click', event => {
        document.querySelectorAll('[data-feedback-detail] .detail-menu[open]').forEach(menu => {
            if (!menu.contains(event.target)) menu.open = false;
        });
    });
    window.hrmsFeedbackDetail = attach;
    document.addEventListener('hrms:page-ready', attach);
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', attach, { once: true });
    else attach();
})();
