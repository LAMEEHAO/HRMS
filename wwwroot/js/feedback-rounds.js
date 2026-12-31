(() => {
    let menuEvents;

    function attach() {
        const root = document.querySelector('[data-rounds]');
        if (root?.dataset.attached) return;
        menuEvents?.abort();
        if (!root) return;
        menuEvents = new AbortController();
        root.dataset.attached = 'true';

        const cards = root.querySelector('[data-rounds-list="cards"]');
        const table = root.querySelector('[data-rounds-list="table"]');
        const lists = [cards, table.querySelector('tbody')];
        const entries = lists.map(list => [...list.querySelectorAll('[data-round-entry]')]);
        const search = root.querySelector('[data-rounds-search]');
        const kind = root.querySelector('[data-rounds-kind]');
        const sort = root.querySelector('[data-rounds-sort]');
        const filters = [...root.querySelectorAll('[data-rounds-filter]')];
        const views = [...root.querySelectorAll('[data-rounds-view]')];
        const count = root.querySelector('[data-rounds-count]');
        const empty = root.querySelector('[data-rounds-empty]');
        const initial = root.querySelector('[data-rounds-empty-initial]');
        const filtered = root.querySelector('[data-rounds-empty-filtered]');
        const completion = root.querySelector('[data-rounds-completion]');
        const ring = completion.querySelector('[data-rounds-ring]');
        const metricValues = [...root.querySelectorAll('[data-rounds-value]')];
        const reduceMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
        const numberFrames = new WeakMap();
        const effects = new WeakMap();
        let status = 'ALL';
        let view = 'cards';

        function play(element, frames, duration) {
            effects.get(element)?.cancel();
            if (!reduceMotion.matches) {
                const animation = element.animate(frames, { duration, easing: 'cubic-bezier(.2, .7, .3, 1)' });
                effects.set(element, animation);
            }
        }

        function animateNumber(element, from) {
            const target = Number(element.dataset.roundsValue);
            const unit = element.dataset.roundsUnit ?? '';
            const formatter = new Intl.NumberFormat(document.documentElement.lang || undefined);
            const format = value => formatter.format(value) + unit;
            element.parentElement.querySelector('[data-rounds-readable-value]').textContent = format(target);
            cancelAnimationFrame(numberFrames.get(element));
            const setValue = value => {
                element.textContent = format(value);
                element.dataset.roundsDisplayedValue = String(value);
            };

            if (reduceMotion.matches || from === target) {
                setValue(target);
                return;
            }
            const started = performance.now();
            function tick(now) {
                const progress = Math.max(0, Math.min(1, (now - started) / 340));
                setValue(Math.round(from + (target - from) * (1 - (1 - progress) ** 3)));
                if (progress < 1) numberFrames.set(element, requestAnimationFrame(tick));
            }
            setValue(from);
            numberFrames.set(element, requestAnimationFrame(tick));
        }

        function animateRing(from = 100) {
            const offset = 100 - Number(completion.querySelector('[data-rounds-value]').dataset.roundsValue);
            ring.setAttribute('stroke-dashoffset', String(offset));
            play(ring, [{ strokeDashoffset: String(from) }, { strokeDashoffset: String(offset) }], 360);
        }

        metricValues.forEach(element => animateNumber(element, 0));
        animateRing();
        const metricObserver = new MutationObserver(changes => {
            changes.forEach(({ target }) => {
                animateNumber(target, Number(target.dataset.roundsDisplayedValue));
                if (completion.contains(target)) animateRing(Number.parseFloat(getComputedStyle(ring).strokeDashoffset));
            });
        });
        metricValues.forEach(element => metricObserver.observe(element, { attributeFilter: ['data-rounds-value'] }));
        menuEvents.signal.addEventListener('abort', () => {
            metricObserver.disconnect();
            metricValues.forEach(element => cancelAnimationFrame(numberFrames.get(element)));
        }, { once: true });

        root.querySelectorAll('.rounds-metric').forEach(button => button.addEventListener('click', () => {
            play(button.querySelector('.rounds-metric-icon, .rounds-ring'), [
                { transform: 'scale(1)', offset: 0 },
                { transform: 'scale(1.14)', offset: .45 },
                { transform: 'scale(1)', offset: 1 }
            ], 260);
        }));
        completion.addEventListener('click', () => {
            const selected = completion.getAttribute('aria-pressed') === 'true';
            completion.setAttribute('aria-pressed', String(!selected));
            if (!selected) animateRing();
        });

        completion.addEventListener('blur', () => completion.setAttribute('aria-pressed', 'false'));

        function render({ reorder = false, animate = false } = {}) {
            const terms = search.value.toLocaleLowerCase().trim().split(/\s+/).filter(Boolean);
            const matches = ({ dataset }) => (
                (status === 'ALL' || dataset.state === status) &&
                (!kind.value || dataset.kind === kind.value) &&
                terms.every(term => dataset.search.toLocaleLowerCase().includes(term))
            );
            entries.forEach((rows, index) => {
                if (reorder) {
                    rows.sort((a, b) => {
                        const newest = Number(b.dataset.created) - Number(a.dataset.created);
                        return sort.value === 'deadline' ? Number(a.dataset.due) - Number(b.dataset.due) || newest : newest;
                    });
                    lists[index].append(...rows);
                }
                rows.forEach(row => { row.hidden = !matches(row); });
            });

            const visible = entries[0].filter(row => !row.hidden).length;
            const countText = visible === 1 ? count.dataset.singular : count.dataset.format.replace('{0}', String(visible));
            if (count.textContent !== countText) count.textContent = countText;
            cards.hidden = !visible || view !== 'cards';
            table.hidden = !visible || view !== 'table';
            empty.hidden = visible > 0;
            initial.hidden = entries[0].length > 0;
            filtered.hidden = !entries[0].length;
            filters.forEach(button => button.setAttribute('aria-pressed', String(button.dataset.roundsFilter === status)));

            if (animate) {
                const results = visible ? (view === 'cards' ? cards : table) : empty;
                play(results, [{ opacity: .45 }, { opacity: 1 }], 220);
            }
        }

        root.querySelector('[data-rounds-controls]').hidden = false;
        filters.forEach(button => button.addEventListener('click', () => {
            const next = button.dataset.roundsFilter;
            status = next === status ? 'ALL' : next;
            render({ animate: true });
        }));
        views.forEach(button => button.addEventListener('click', event => {
            if (event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
            if (view === button.dataset.roundsView) return;
            view = button.dataset.roundsView;
            if (window.hrmsSlidingTabs) window.hrmsSlidingTabs.activate(button.parentElement, button);
            else views.forEach(tab => {
                tab.setAttribute('aria-selected', String(tab === button));
                tab.tabIndex = tab === button ? 0 : -1;
            });
            render();
        }));
        search.addEventListener('input', () => render({ animate: true }));
        kind.addEventListener('change', () => render({ animate: true }));
        sort.addEventListener('change', () => render({ reorder: true, animate: true }));
        root.querySelector('[data-rounds-reset]').addEventListener('click', () => {
            status = 'ALL';
            search.value = '';
            kind.value = '';
            render({ animate: true });
            search.focus();
        });

        const dialog = root.querySelector('[data-rounds-preview-dialog]');
        const close = dialog.querySelector('[data-rounds-close]');
        const title = dialog.querySelector('[data-rounds-preview-title]');
        const body = dialog.querySelector('[data-rounds-preview-body]');
        const skeleton = dialog.querySelector('[data-rounds-loading]');
        const error = dialog.querySelector('[data-rounds-error]');
        let request;
        let activeEntry;
        let returnFocus;

        async function loadPreview() {
            request?.abort();
            const controller = new AbortController();
            request = controller;
            body.setAttribute('aria-busy', 'true');
            body.replaceChildren(skeleton.content.cloneNode(true));
            body.scrollTop = 0;
            try {
                const response = await fetch(activeEntry.dataset.previewUrl, {
                    signal: controller.signal,
                    credentials: 'same-origin',
                    headers: { 'X-Requested-With': 'XMLHttpRequest' }
                });
                if (!response.ok) throw new Error('Round preview unavailable');
                const html = new DOMParser().parseFromString(await response.text(), 'text/html');
                const preview = html.querySelector('[data-round-preview-content]');
                if (!preview) throw new Error('Round preview unavailable');
                if (request === controller && !controller.signal.aborted) body.replaceChildren(preview);
            } catch {
                if (request === controller && !controller.signal.aborted) body.replaceChildren(error.content.cloneNode(true));
            } finally {
                if (request === controller && !controller.signal.aborted) body.setAttribute('aria-busy', 'false');
            }
        }

        function openPreview(entry, trigger) {
            activeEntry = entry;
            returnFocus = trigger;
            title.textContent = entry.dataset.roundTitle;
            dialog.showModal();
            close.focus();
            void loadPreview();
        }

        close.addEventListener('click', () => dialog.close());
        dialog.addEventListener('click', event => {
            if (event.target === dialog) dialog.close();
            if (event.target.closest('[data-rounds-retry]')) {
                close.focus();
                void loadPreview();
            }
        });
        dialog.addEventListener('close', () => {
            request?.abort();
            returnFocus?.focus({ preventScroll: true });
        });

        const menus = [...root.querySelectorAll('[data-round-menu]')];
        function setMenu(menu, open) {
            const toggle = menu.querySelector('[data-round-menu-toggle]');
            toggle.setAttribute('aria-expanded', String(open));
            document.getElementById(toggle.getAttribute('aria-controls')).hidden = !open;
            menu.classList.toggle('is-open', open);
        }

        menus.forEach(menu => { menu.hidden = false; });
        document.addEventListener('click', event => {
            if (!root.isConnected) return;
            menus.filter(menu => menu.classList.contains('is-open') && !menu.contains(event.target))
                .forEach(menu => setMenu(menu, false));
        }, { signal: menuEvents.signal });
        root.addEventListener('click', event => {
            const toggle = event.target.closest('[data-round-menu-toggle]');
            if (toggle) {
                setMenu(toggle.closest('[data-round-menu]'), toggle.getAttribute('aria-expanded') !== 'true');
                return;
            }
            const trigger = event.target.closest('[data-round-preview]');
            const card = event.target.closest('.rounds-card');
            if (trigger && !event.metaKey && !event.ctrlKey && !event.altKey && !event.shiftKey) {
                event.preventDefault();
                const menu = trigger.closest('[data-round-menu]');
                if (menu) setMenu(menu, false);
                openPreview(trigger.closest('[data-round-entry]'), menu?.querySelector('button') ?? trigger);
            } else if (card && !event.target.closest('a, button, [data-round-menu]') && !window.getSelection()?.toString()) {
                openPreview(card, card.querySelector('[data-round-preview]'));
            }
        });
        root.addEventListener('keydown', event => {
            const menu = event.target.closest('.rounds-menu.is-open');
            if (menu && event.key === 'Escape') {
                setMenu(menu, false);
                menu.querySelector('button').focus();
            }
        });
        root.addEventListener('focusout', event => {
            const menu = event.target.closest('.rounds-menu.is-open');
            if (menu && event.relatedTarget && !menu.contains(event.relatedTarget)) setMenu(menu, false);
        });
        render();
    }

    document.addEventListener('hrms:page-ready', attach);
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', attach);
    else attach();
})();
