(() => {
    const root = document.querySelector('[data-score-workspace]');
    if (!root || root.dataset.ready) return;
    root.dataset.ready = 'true';

    const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)');
    const format = new Intl.NumberFormat(document.documentElement.lang || undefined);
    let pending;
    let debounce;
    let retry;

    function animateCounts(previous = new Map()) {
        if (reducedMotion.matches) return;
        const counters = [...root.querySelectorAll('[data-score-count]')].map(element => ({
            element,
            from: previous.get(element.closest('[data-score-control]').dataset.scoreControl) ?? 0,
            to: Number(element.dataset.scoreCount)
        }));
        const start = performance.now();
        function tick(now) {
            if (!counters[0]?.element.isConnected) return;
            const progress = Math.min(1, (now - start) / 300);
            for (const { element, from, to } of counters) {
                element.textContent = format.format(Math.round(from + (to - from) * (1 - (1 - progress) ** 3)));
            }
            if (progress < 1 && !reducedMotion.matches) requestAnimationFrame(tick);
            else for (const { element, to } of counters) element.textContent = format.format(to);
        }
        requestAnimationFrame(tick);
    }

    function filtersUrl() {
        const url = new URL(location.pathname, location.origin);
        const form = root.querySelector('[data-score-filters]');
        for (const [key, value] of new FormData(form)) {
            if (value) url.searchParams.set(key, value);
        }
        return url;
    }

    async function refresh(url, replaceHistory = false) {
        clearTimeout(debounce);
        pending?.abort();
        const request = new AbortController();
        pending = request;
        retry = () => refresh(url, replaceHistory);
        root.setAttribute('aria-busy', 'true');
        root.querySelector('[data-score-error]').hidden = true;
        try {
            const response = await fetch(url, { signal: request.signal });
            if (request.signal.aborted || !root.isConnected) return;
            if (response.redirected) {
                location.assign(response.url);
                return;
            }
            if (!response.ok) throw new Error('Scorecards unavailable');
            const nextPage = new DOMParser().parseFromString(await response.text(), 'text/html');
            const next = nextPage.querySelector('[data-score-workspace]');
            if (request.signal.aborted || !root.isConnected) return;
            if (!next) throw new Error('Scorecards missing');

            const active = document.activeElement;
            const field = active?.matches('[data-score-filters] :is(input,select)') ? active.name : null;
            const selection = field === 'Search' ? [active.selectionStart, active.selectionEnd] : null;
            const control = active?.matches('[data-score-control]:focus-visible') ? active.dataset.scoreControl : null;
            const recovery = active?.matches('[data-score-retry]');
            const counters = new Map([...root.querySelectorAll('.score-tile')].map(tile =>
                [tile.dataset.scoreControl, Number(tile.querySelector('[data-score-count]').dataset.scoreCount)]));
            for (const selector of ['.score-tiles', '[data-score-filters]', '[data-score-results]']) {
                root.querySelector(selector).replaceWith(next.querySelector(selector));
            }
            for (const selector of ['[data-appraisal-hero]', '[data-appraisal-feedback]', '[data-score-summary]']) {
                const current = root.querySelector(selector);
                const replacement = next.querySelector(selector);
                if (!current || !replacement) continue;
                if (selector === '[data-score-summary]' ? !current.isEqualNode(replacement) :
                    current.dataset.cycle !== replacement.dataset.cycle) current.replaceWith(replacement);
            }
            const tabs = nextPage.querySelector('[data-appraisal-hub-tabs]');
            if (tabs) document.querySelector('[data-appraisal-hub-tabs]')?.replaceWith(tabs);
            const exportLink = nextPage.querySelector('[data-score-export]');
            if (exportLink) document.querySelector('[data-score-export]')?.setAttribute('href', exportLink.getAttribute('href'));
            if (location.href !== url.href) history[replaceHistory ? 'replaceState' : 'pushState'](history.state, '', url);
            if (field || control || recovery) {
                const target = field ? root.querySelector('[data-score-filters]').elements.namedItem(field) :
                    root.querySelector(`[data-score-control="${CSS.escape(control || '')}"]`);
                (target ?? root.querySelector('[name="Search"]')).focus({ preventScroll: true });
                if (selection && target) target.setSelectionRange(...selection);
            }
            animateCounts(counters);
        } catch (error) {
            if (error.name !== 'AbortError') root.querySelector('[data-score-error]').hidden = false;
        } finally {
            if (pending === request) {
                pending = null;
                root.removeAttribute('aria-busy');
            }
        }
    }

    root.addEventListener('input', event => {
        if (!event.target.matches('[name="Search"]')) return;
        pending?.abort();
        clearTimeout(debounce);
        debounce = setTimeout(() => refresh(filtersUrl(), true), 260);
    });
    root.addEventListener('change', event => {
        if (event.target.matches('[name="CycleFilter"]')) refresh(filtersUrl());
        else if (event.target.matches('[data-score-page-size] select')) {
            const url = filtersUrl();
            url.searchParams.set('ReviewPageSize', event.target.value);
            refresh(url);
        }
    });
    root.addEventListener('submit', event => {
        if (!event.target.matches('[data-score-filters]')) return;
        event.preventDefault();
        refresh(filtersUrl());
    });
    root.addEventListener('keydown', event => {
        if (event.key === ' ' && event.target.matches('[data-score-link][role="button"]')) {
            event.preventDefault();
            event.target.click();
        }
    });
    root.addEventListener('click', event => {
        const link = event.target.closest('[data-score-link]');
        if (link && !event.metaKey && !event.ctrlKey && !event.shiftKey && !event.altKey) {
            event.preventDefault();
            if (link.getAttribute('aria-disabled') === 'true') return;
            const url = new URL(link.href);
            if (!link.matches('.score-clear, .score-empty a')) {
                const current = filtersUrl().searchParams;
                for (const key of ['Search', 'CycleFilter']) {
                    url.searchParams.delete(key);
                    if (current.has(key)) url.searchParams.set(key, current.get(key));
                }
            }
            refresh(url);
        } else if (event.target.closest('[data-score-retry]')) {
            retry?.();
        }
    });
    document.addEventListener('hrms:page-ready', () => {
        if (root.isConnected) return;
        pending?.abort();
        clearTimeout(debounce);
    }, { once: true });
    animateCounts();
})();
