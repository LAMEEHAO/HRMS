(() => {
    function attach(event) {
        const root = event?.type === 'hrms:assignment-management-ready' ? event.target : document;
        const participants = root.querySelector('[data-cycle-participants]');
        if (!participants || participants.dataset.attached) return;
        participants.dataset.attached = 'true';

        const search = participants.querySelector('[data-cycle-search]');
        const filters = [...participants.querySelectorAll('[data-cycle-filter]')];
        const rows = [...participants.querySelectorAll('[data-cycle-row]')];
        const empty = participants.querySelector('[data-cycle-no-results]');
        let active = 'all';
        function filterRows() {
            const query = search.value.trim().toLocaleLowerCase();
            let visible = 0;
            for (const row of rows) {
                row.hidden = !row.dataset.states.split(' ').includes(active) ||
                    !row.dataset.search.toLocaleLowerCase().includes(query);
                if (!row.hidden) visible++;
            }
            empty.hidden = visible > 0;
        }
        search?.addEventListener('input', filterRows);
        function setFilter(value) {
            active = value;
            for (const filter of filters) filter.setAttribute('aria-pressed', String(filter.dataset.cycleFilter === active));
            filterRows();
        }
        for (const button of filters) button.addEventListener('click', () => setFilter(button.dataset.cycleFilter));

        if (search) {
            window.hrmsReturn?.registerFilters(participants, 'cycleParticipants',
                () => ({ query: search.value, active }),
                saved => {
                    search.value = saved.query;
                    setFilter(saved.active);
                });
        }

        for (const trigger of participants.querySelectorAll('.cycle-more-actions')) {
            const menu = participants.querySelector('#' + CSS.escape(trigger.getAttribute('aria-controls')));
            const items = [...menu.querySelectorAll('[role="menuitem"]')];
            let focusLast = false;
            const position = () => {
                const anchor = trigger.getBoundingClientRect();
                menu.style.left = Math.max(8, anchor.right - menu.offsetWidth) + 'px';
                const below = anchor.bottom + 4;
                menu.style.top = (below + menu.offsetHeight <= window.innerHeight - 8
                    ? below : Math.max(8, anchor.top - menu.offsetHeight - 4)) + 'px';
            };
            menu.addEventListener('beforetoggle', event => {
                trigger.setAttribute('aria-expanded', String(event.newState === 'open'));
                if (event.newState === 'open') {
                    const anchor = trigger.getBoundingClientRect();
                    menu.style.left = Math.max(8, anchor.right - 220) + 'px';
                    menu.style.top = anchor.bottom + 4 + 'px';
                }
            });
            menu.addEventListener('toggle', () => {
                if (!menu.matches(':popover-open')) return;
                position();
                (focusLast ? items.at(-1) : items[0])?.focus({ preventScroll: true });
                focusLast = false;
            });
            trigger.addEventListener('keydown', event => {
                if (event.key !== 'ArrowDown' && event.key !== 'ArrowUp') return;
                event.preventDefault();
                focusLast = event.key === 'ArrowUp';
                if (!menu.matches(':popover-open')) menu.showPopover();
                else {
                    (focusLast ? items.at(-1) : items[0])?.focus();
                    focusLast = false;
                }
            });
            menu.addEventListener('keydown', event => {
                const index = items.indexOf(document.activeElement);
                const length = items.length;
                if (event.key === 'Escape' || event.key === 'Tab') {
                    if (event.key === 'Escape') event.preventDefault();
                    menu.hidePopover();
                    trigger.focus({ preventScroll: true });
                    return;
                }
                const next = { ArrowDown: (index + 1) % length, ArrowUp: (index - 1 + length) % length,
                    Home: 0, End: length - 1 }[event.key];
                if (next === undefined) return;
                event.preventDefault();
                items[next]?.focus();
            });
        }

        function configureManageDialog(dialog, field) {
            const sections = [...dialog.querySelectorAll('[data-cycle-section]')];
            const selected = sections.find(section => section.dataset.cycleSection === field);
            for (const section of sections) section.hidden = Boolean(selected && section !== selected);
            dialog.classList.toggle('cycle-manage-focused', Boolean(selected));
            const title = dialog.querySelector('[data-cycle-manage-title]');
            title.textContent = selected?.dataset.cycleSectionTitle ?? title.dataset.cycleDefaultTitle;
        }

        participants.addEventListener('click', event => {
            const trigger = event.target.closest('[data-cycle-open]');
            const row = event.target.closest('[data-dialog]');
            if (!trigger && (!row || event.target.closest('button,a,input,select,[popover]'))) return;
            const dialog = participants.querySelector('#' + CSS.escape(trigger?.dataset.cycleOpen ?? row.dataset.dialog));
            if (!dialog?.showModal || dialog.open) return;
            const openMenu = trigger?.closest('.cycle-actions-menu');
            if (openMenu) {
                openMenu.hidePopover();
                participants.querySelector(`[aria-controls="${openMenu.id}"]`)?.focus({ preventScroll: true });
            }
            const field = trigger?.dataset.cycleFocus;
            configureManageDialog(dialog, field);
            dialog.showModal();
            if (field) dialog.querySelector(`[data-cycle-field="${field}"]`)?.focus();
        });

        for (const dialog of participants.querySelectorAll('[data-cycle-manage]')) {
            dialog.querySelector('[data-cycle-close]').addEventListener('click', () => dialog.close());
            if (dialog.dataset.cycleReopen === 'true' && !dialog.open) {
                configureManageDialog(dialog, dialog.dataset.cycleFailedSection);
                dialog.showModal();
            }
        }
        for (const form of participants.querySelectorAll('[data-cycle-action]')) {
            const button = form.querySelector('button[type="submit"], button[name="operation"]');
            const reason = form.elements['Input.Reason'];
            const refresh = () => { button.disabled = !form.checkValidity() || !reason.value.trim(); };
            form.addEventListener('input', refresh);
            form.addEventListener('change', refresh);
            refresh();
        }

        if (participants.closest('[data-assignment-management-dialog]')) return;
        const saveKey = 'appraisal-participant-save:' + location.pathname + location.search;
        try {
            const savedId = sessionStorage.getItem(saveKey);
            sessionStorage.removeItem(saveKey);
            const toast = document.querySelector('[data-appraisal-message]');
            if (savedId && toast) {
                const row = document.getElementById(`cycle-participant-${savedId}`);
                toast.classList.add('cycle-saved-toast');
                setTimeout(() => toast.classList.remove('cycle-saved-toast'), 4500);
                requestAnimationFrame(() => row?.classList.add('cycle-row-saved'));
            }
        } catch { /* The normal page confirmation still works without session storage. */ }
        document.addEventListener('submit', event => {
            if (!participants.isConnected || event.defaultPrevented ||
                !event.target.matches('[data-cycle-action]') || !participants.contains(event.target)) return;
            try { sessionStorage.setItem(saveKey, event.target.elements['Input.Id'].value); }
            catch { /* The normal page confirmation still works without session storage. */ }
        });

    }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', attach);
    else attach();
    document.addEventListener('hrms:page-ready', attach);
    document.addEventListener('hrms:assignment-management-ready', attach);
})();
