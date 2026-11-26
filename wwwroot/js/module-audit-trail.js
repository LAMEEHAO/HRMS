(() => {
    const root = document.querySelector('[data-audit-trail]');
    if (!root || root.dataset.ready) return;
    root.dataset.ready = 'true';

    const motion = matchMedia('(prefers-reduced-motion: reduce)');
    let pending;
    let debounce;
    let retry;
    let activeIndex = -1;
    let returnFocus;

    const toolbar = () => root.querySelector('[data-audit-form]');
    const rows = () => [...root.querySelectorAll('[data-audit-key]')];
    const drawer = () => root.querySelector('[data-audit-drawer]');
    const setToolbarHeight = () => root.style.setProperty('--audit-toolbar-height', `${toolbar().offsetHeight}px`);

    function formUrl() {
        const form = toolbar();
        const url = new URL(form.action);
        for (const [name, value] of new FormData(form)) {
            if (value && value !== 'false' && !(name === 'Filter.PageSize' && value === '25')) url.searchParams.set(name, value);
        }
        return url;
    }

    function countUp() {
        if (motion.matches) return;
        const counters = [...root.querySelectorAll('[data-audit-count]')];
        const format = new Intl.NumberFormat(document.documentElement.lang || undefined);
        const start = performance.now();
        function tick(now) {
            if (!root.isConnected || !counters[0]?.isConnected) return;
            const progress = Math.min(1, (now - start) / 300);
            for (const counter of counters) {
                counter.textContent = format.format(Math.round(Number(counter.dataset.auditCount) * (1 - (1 - progress) ** 3)));
            }
            if (progress < 1) requestAnimationFrame(tick);
        }
        requestAnimationFrame(tick);
    }

    async function load(url, { replace = false, openEdge = null } = {}) {
        clearTimeout(debounce);
        pending?.abort();
        const request = new AbortController();
        pending = request;
        retry = () => load(url, { replace, openEdge });
        root.setAttribute('aria-busy', 'true');
        root.querySelector('[data-audit-error]').hidden = true;
        try {
            const response = await fetch(url, { signal: request.signal });
            if (response.status === 401 || response.status === 403 || response.redirected) {
                if (!request.signal.aborted) location.assign(response.url || url);
                return;
            }
            if (!response.ok && response.status !== 400) throw new Error('Audit history unavailable');
            const incoming = new DOMParser().parseFromString(await response.text(), 'text/html').querySelector('[data-audit-trail]');
            if (!incoming) throw new Error('Audit history missing');
            if (request.signal.aborted || !root.isConnected) return;

            const active = document.activeElement;
            const activeName = active?.matches('input, select') ? active.name : null;
            const pageSizeFocused = active?.matches('[data-audit-size]');
            const popoverId = active?.closest('[popover]:popover-open')?.id;
            const selection = active?.matches('input[type="search"]') ? [active.selectionStart, active.selectionEnd] : null;
            const focusedLink = active?.matches('[data-audit-link]:focus-visible') ? active : null;
            const focusedDay = focusedLink?.dataset.auditDay;
            const coverageOpen = root.querySelector('.audit-coverage').open;
            resize.unobserve(toolbar());
            root.replaceChildren(...incoming.childNodes);
            resize.observe(toolbar());
            setToolbarHeight();
            root.querySelector('.audit-coverage').open = coverageOpen;
            if (location.href !== url.href) history[replace ? 'replaceState' : 'pushState'](history.state, '', url);

            if (openEdge !== null) {
                const index = openEdge > 0 ? 0 : rows().length - 1;
                openEvent(index, rows()[index]?.querySelector('[data-audit-open]'));
            } else if (activeName || pageSizeFocused || focusedLink) {
                if (popoverId) document.getElementById(popoverId)?.showPopover();
                const matching = pageSizeFocused ? root.querySelector('[data-audit-size]') :
                    activeName ? toolbar().elements.namedItem(activeName) :
                    focusedDay ? root.querySelector(`[data-audit-day="${CSS.escape(focusedDay)}"]`) :
                    [...root.querySelectorAll('[data-audit-link]')]
                        .find(link => link.href === focusedLink.href || link.textContent.trim() === focusedLink.textContent.trim());
                const target = matching ?? toolbar().elements.namedItem('Filter.Search');
                target?.focus({ preventScroll: true });
                if (selection && target?.type === 'search') target.setSelectionRange(...selection);
            }
        } catch (error) {
            if (error.name !== 'AbortError') root.querySelector('[data-audit-error]').hidden = false;
        } finally {
            if (pending === request) root.removeAttribute('aria-busy');
        }
    }

    function openEvent(index, trigger) {
        const row = rows()[index];
        if (!row) return;
        const template = [...root.querySelectorAll('[data-audit-detail]')].find(item => item.dataset.auditDetail === row.dataset.auditKey);
        if (!template) return;
        const dialog = drawer();
        const body = dialog.querySelector('[data-audit-drawer-body]');
        const wasOpen = dialog.open;
        activeIndex = index;
        if (!wasOpen) returnFocus = trigger;
        body.replaceChildren(template.content.cloneNode(true));
        body.scrollTop = 0;
        dialog.querySelector('[data-audit-copy-status]').textContent = '';
        for (const button of dialog.querySelectorAll('[data-audit-move]')) {
            const step = Number(button.dataset.auditMove);
            button.disabled = !rows()[index + step] && !root.querySelector(step < 0 ? '[data-audit-prev-page]' : '[data-audit-next-page]');
        }
        if (!wasOpen) dialog.showModal();
    }

    root.addEventListener('click', async event => {
        const target = event.target;
        const link = target.closest('[data-audit-link]');
        if (link && !event.metaKey && !event.ctrlKey && !event.shiftKey && !event.altKey) {
            event.preventDefault();
            load(new URL(link.href));
            return;
        }
        const preset = target.closest('[data-audit-from]');
        if (preset) {
            toolbar().elements.namedItem('Filter.From').value = preset.dataset.auditFrom;
            toolbar().elements.namedItem('Filter.To').value = preset.dataset.auditTo;
            toolbar().elements.namedItem('Filter.ActivityDay').value = '';
            root.querySelector('#audit-dates').hidePopover();
            root.querySelector('.audit-date-toggle').focus();
            load(formUrl());
            return;
        }
        if (target.closest('[data-audit-custom]')) toolbar().elements.namedItem('Filter.From').focus();
        if (target.closest('[data-audit-retry]')) retry?.();
        const row = target.closest('[data-audit-key]');
        const trigger = target.closest('[data-audit-open]');
        if (row && (trigger || !target.closest('a, button'))) openEvent(rows().indexOf(row), trigger ?? row.querySelector('[data-audit-open]'));
        const move = target.closest('[data-audit-move]');
        if (move) {
            const step = Number(move.dataset.auditMove);
            const nextIndex = activeIndex + step;
            if (rows()[nextIndex]) openEvent(nextIndex);
            else {
                const pagination = root.querySelector(step < 0 ? '[data-audit-prev-page]' : '[data-audit-next-page]');
                if (pagination && root.getAttribute('aria-busy') !== 'true') {
                    load(new URL(pagination.href), { openEdge: step });
                }
            }
        }
        if (target === drawer()) drawer().close();
        const copy = target.closest('[data-audit-copy]');
        if (copy) {
            const status = drawer().querySelector('[data-audit-copy-status]');
            try {
                await navigator.clipboard.writeText(copy.dataset.auditCopy);
                status.textContent = status.dataset.copied;
            } catch {
                status.textContent = status.dataset.failed;
            }
        }
    });

    root.addEventListener('close', event => {
        if (event.target.matches('[data-audit-drawer]')) returnFocus?.focus({ preventScroll: true });
    }, true);
    root.addEventListener('keydown', event => {
        if (event.key === ' ' && event.target.matches('[data-audit-link][role="button"]')) {
            event.preventDefault();
            event.target.click();
        }
    });
    root.addEventListener('submit', event => {
        if (!event.target.matches('[data-audit-form]')) return;
        event.preventDefault();
        load(formUrl());
    });
    root.addEventListener('input', event => {
        if (!event.target.matches('[name="Filter.Search"], [name="Filter.Actor"]')) return;
        pending?.abort();
        clearTimeout(debounce);
        if (event.target.validity.valid) debounce = setTimeout(() => load(formUrl(), { replace: true }), 300);
    });
    root.addEventListener('change', event => {
        if (event.target.matches('[data-audit-size]')) {
            const url = formUrl();
            url.searchParams.set('Filter.PageSize', event.target.value);
            load(url);
        }
        if (!event.target.validity?.valid) return;
        if (event.target.matches('[name="Filter.From"], [name="Filter.To"]')) {
            toolbar().elements.namedItem('Filter.ActivityDay').value = '';
            load(formUrl());
        } else if (event.target.matches('[name="Filter.Area"]')) {
            load(formUrl());
        }
    });

    const resize = new ResizeObserver(setToolbarHeight);
    resize.observe(toolbar());
    setToolbarHeight();
    document.addEventListener('hrms:page-ready', () => {
        if (!root.isConnected) {
            pending?.abort();
            clearTimeout(debounce);
            resize.disconnect();
        }
    }, { once: true });
    countUp();
})();
