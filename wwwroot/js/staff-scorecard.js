(() => {
    const root = document.querySelector('[data-staff-register]');
    if (!root || root.dataset.ready) return;
    root.dataset.ready = 'true';

    const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)');
    let pending;
    let debounce;
    let retry;
    let previewTrigger;

    function animateCounts() {
        if (reducedMotion.matches) return;
        const counts = [...root.querySelectorAll('[data-staff-count]')];
        const format = new Intl.NumberFormat(document.documentElement.lang || undefined);
        const start = performance.now();
        function frame(now) {
            if (!root.isConnected || !counts[0]?.isConnected) return;
            const progress = Math.min(1, (now - start) / 300);
            for (const count of counts) {
                count.textContent = format.format(Math.round(Number(count.dataset.staffCount) * (1 - (1 - progress) ** 3)));
            }
            if (progress < 1) requestAnimationFrame(frame);
        }
        requestAnimationFrame(frame);
    }

    function filtersUrl() {
        const form = root.querySelector('[data-staff-form]');
        const url = new URL(form.action);
        for (const [key, value] of new FormData(form)) {
            if (value) url.searchParams.set(key, value);
        }
        return url;
    }

    function previewView(view) {
        const views = root.querySelector('.staff-views');
        views.dataset.previewView = view;
        const table = root.querySelector('.staff-table-wrap');
        if (table) {
            const cards = view ? view === 'cards' : views.lastElementChild.getAttribute('aria-pressed') === 'true';
            table.classList.toggle('staff-card-view', cards);
        }
    }

    async function refresh(url, replaceHistory = false, view = '') {
        clearTimeout(debounce);
        pending?.abort();
        const request = new AbortController();
        pending = request;
        retry = () => refresh(url, replaceHistory, view);
        previewView(view);
        root.setAttribute('aria-busy', 'true');
        root.querySelector('[data-staff-error]').hidden = true;
        try {
            const response = await fetch(url, { signal: request.signal });
            if (!response.ok) throw new Error('Review register unavailable');
            const html = new DOMParser().parseFromString(await response.text(), 'text/html');
            const next = html.querySelector('[data-staff-register]');
            if (!next) {
                if (response.redirected) { location.assign(response.url); return; }
                throw new Error('Review register missing');
            }
            if (request.signal.aborted || !root.isConnected) return;
            const active = document.activeElement;
            const searchActive = active?.matches('[data-staff-form] [name="Search"]');
            const focusKey = active?.matches(':focus-visible') && active.closest('[data-staff-link]')?.textContent.trim().replace(/\s+\d+$/, '');
            const field = active?.matches('[data-staff-form] select') ? `[name="${active.name}"]` :
                active?.matches('[data-staff-size]') ? '[data-staff-size]' : null;
            const searchValue = searchActive ? active.value : null;
            root.replaceChildren(...next.childNodes);
            if (searchActive) {
                const search = root.querySelector('[name="Search"]');
                search.value = searchValue;
                search.focus({ preventScroll: true });
            } else if (field) {
                root.querySelector(field)?.focus({ preventScroll: true });
            } else if (focusKey) {
                const matching = [...root.querySelectorAll('[data-staff-link]')]
                    .find(link => link.textContent.trim().replace(/\s+\d+$/, '') === focusKey);
                (matching ?? root.querySelector('[name="Search"]')).focus({ preventScroll: true });
            }
            if (location.href !== url.href) history[replaceHistory ? 'replaceState' : 'pushState'](history.state, '', url);
        } catch (error) {
            if (error.name !== 'AbortError') root.querySelector('[data-staff-error]').hidden = false;
        } finally {
            if (pending === request) {
                previewView('');
                root.removeAttribute('aria-busy');
            }
        }
    }

    function showPreview(row, trigger) {
        const dialog = root.querySelector('[data-staff-preview]');
        const body = dialog.querySelector('[data-staff-preview-body]');
        const person = row.querySelector('.staff-person').cloneNode(true);
        const identity = document.createElement('div');
        identity.className = 'staff-person';
        identity.append(...person.childNodes);
        const review = row.querySelector('[data-staff-review]').cloneNode(true);
        review.classList.replace('company-cancel-button', 'company-primary-button');
        body.replaceChildren(identity, ...[...row.querySelectorAll('[data-staff-preview-field]')].map(field => field.cloneNode(true)), review);
        row.querySelector('.staff-menu:popover-open')?.hidePopover();
        previewTrigger = trigger;
        dialog.showModal();
    }

    root.addEventListener('input', event => {
        if (!event.target.matches('[data-staff-form] [name="Search"]')) return;
        pending?.abort();
        clearTimeout(debounce);
        debounce = setTimeout(() => refresh(filtersUrl(), true), 250);
    });

    root.addEventListener('change', event => {
        if (event.target.matches('[data-staff-form] select')) refresh(filtersUrl());
        if (event.target.matches('[data-staff-size]')) {
            const url = filtersUrl();
            url.searchParams.set('ReviewPageSize', event.target.value);
            refresh(url);
        }
    });

    root.addEventListener('submit', event => {
        if (!event.target.matches('[data-staff-form]')) return;
        event.preventDefault();
        refresh(filtersUrl());
    });

    root.addEventListener('keydown', event => {
        if (event.key === ' ' && event.target.matches('[data-staff-link][role="button"]')) {
            event.preventDefault();
            event.target.click();
        }
    });

    root.addEventListener('click', event => {
        const link = event.target.closest('[data-staff-link]');
        if (link && !event.metaKey && !event.ctrlKey && !event.shiftKey && !event.altKey) {
            event.preventDefault();
            const url = new URL(link.href);
            if (!link.matches('.staff-clear')) {
                const filters = filtersUrl().searchParams;
                for (const key of ['Search', 'CycleFilter', 'DepartmentFilter', 'SiteFilter']) {
                    url.searchParams.delete(key);
                    if (filters.has(key)) url.searchParams.set(key, filters.get(key));
                }
            }
            const view = link.closest('.staff-views') ? url.searchParams.get('ReviewView') : '';
            refresh(url, false, view);
            return;
        }
        if (event.target.closest('[data-staff-retry]')) retry?.();

        const row = event.target.closest('[data-staff-row]');
        const trigger = event.target.closest('[data-staff-open]');
        if (row && (trigger || !event.target.closest('a, button, [popover]'))) {
            showPreview(row, trigger?.closest('[popover]') ? row.querySelector('.staff-more') : row.querySelector('.staff-person'));
        }
        const dialog = event.target.closest('[data-staff-preview]');
        if (dialog === event.target) dialog.close();
    });

    root.addEventListener('close', event => {
        if (event.target.matches('[data-staff-preview]')) previewTrigger?.focus({ preventScroll: true });
    }, true);

    animateCounts();
})();
