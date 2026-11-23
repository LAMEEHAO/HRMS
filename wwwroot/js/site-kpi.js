(() => {
    'use strict';
    const page = document.querySelector('.site-kpi-page');
    const root = page?.querySelector('[data-site-workspace]');
    if (!root || root.dataset.ready) return;
    root.dataset.ready = 'true';

    const records = [...root.querySelectorAll('[data-site-record]')];
    const objectives = records.filter(record => record.tagName === 'ARTICLE');
    const statusButtons = [...root.querySelectorAll('[data-site-status]')];
    const countLabels = [...root.querySelectorAll('[data-site-count]')];
    const siteButtons = [...root.querySelectorAll('[data-site-select]')];
    const viewButtons = [...root.querySelectorAll('[data-site-view]')];
    const lists = [...root.querySelectorAll('[data-site-list]')];
    const groups = [...root.querySelectorAll('[data-site-group]')];
    const search = root.querySelector('#site-search');
    const cycle = root.querySelector('#site-cycle');
    const clearFilters = [...root.querySelectorAll('[data-site-clear]')];
    const empty = root.querySelector('[data-site-empty]');
    const results = root.querySelector('[data-site-results]');
    const scoreGauge = root.querySelector('.site-gauge');
    const scoreNumber = root.querySelector('[data-site-score-number]');
    const scoreArc = root.querySelector('[data-site-gauge]');
    const scoreUnit = root.querySelector('.site-score-unit');
    const scoreCaption = root.querySelector('[data-site-shortfall]');
    const scoreSample = root.querySelector('[data-site-sample]');
    const reduce = matchMedia('(prefers-reduced-motion: reduce)');
    const format = new Intl.NumberFormat(document.documentElement.lang || undefined, { maximumFractionDigits: 2 });
    const motion = { duration: 340, easing: 'ease-out' };
    const progressMotion = { duration: 390, easing: 'cubic-bezier(.25, .65, .35, 1)' };
    let status = 'all';
    let site = '';
    let view = 'cards';
    let numberFrame;
    let ringAnimation;
    let fade;
    let loadTimer;

    records.forEach(record => { record.dataset.kpiStatus = record.dataset.status; });

    const hasStatus = (record, filter) => filter === 'all' || (
        filter === 'unrecorded' ? ['overdue', 'missing'].includes(record.dataset.status) : record.dataset.status === filter
    );

    function render(animate = false, initial = false) {
        const query = search.value.trim().toLocaleLowerCase();
        const inScope = record => (!site || record.dataset.siteKey === site) &&
            record.dataset.search.toLocaleLowerCase().includes(query);
        const scoped = objectives.filter(inScope);
        records.forEach(record => { record.hidden = !inScope(record) || !hasStatus(record, status); });
        groups.forEach(group => {
            const count = group.querySelectorAll('[data-site-record]:not([hidden])').length;
            group.hidden = count === 0;
            group.querySelector('[data-site-group-count]').textContent = t(count === 1 ? '{0} objective' : '{0} objectives', format.format(count));
        });

        statusButtons.forEach(button => button.setAttribute('aria-pressed', String(button.dataset.siteStatus === status)));
        root.querySelector('.site-chip-scroll [data-site-status="unrecorded"]').hidden = status !== 'unrecorded';
        siteButtons.forEach(button => button.setAttribute('aria-pressed', String(button.dataset.siteSelect === site)));
        viewButtons.forEach(button => button.setAttribute('aria-pressed', String(button.dataset.siteView === view)));

        const counts = countLabels.map(element => {
            const count = scoped.filter(record => hasStatus(record, element.dataset.siteCount)).length;
            element.closest('button').dataset.empty = String(count === 0);
            return { element, count };
        });

        const count = scoped.filter(record => hasStatus(record, status)).length;
        results.textContent = t(objectives.length === 1 ? '{0} of {1} objective on this page' : '{0} of {1} objectives on this page', format.format(count), format.format(objectives.length));
        clearFilters.forEach(button => { button.hidden = !(site || status !== 'all' || search.value); });
        lists.forEach(list => { list.hidden = !count || list.dataset.siteList !== view; });
        empty.hidden = count > 0;

        const bySite = new Map();
        scoped.forEach(record => {
            const key = record.dataset.siteKey;
            const stats = bySite.get(key) ?? { sum: 0, measured: 0 };
            const value = record.dataset.siteAttainment;
            if (value !== '') {
                stats.sum += Number(value);
                stats.measured++;
            }
            bySite.set(key, stats);
        });
        const measured = [...bySite.values()].filter(stats => stats.measured > 0);
        const score = measured.length ? measured.reduce((total, stats) => total + stats.sum / stats.measured, 0) / measured.length : null;
        const scoreState = score === null ? 'missing' : score >= 100 ? 'met' : 'behind';
        scoreGauge.dataset.kpiStatus = scoreState;
        scoreGauge.setAttribute('aria-label', score === null ? t('No recorded site attainment') : t('Average site attainment {0} percent', format.format(score)));
        scoreSample.textContent = t(bySite.size === 1 ? '{0} of {1} site measured' : '{0} of {1} sites measured', format.format(measured.length), format.format(bySite.size));
        scoreCaption.textContent = score === null ? t('No recorded site attainment') : score >= 100 ? t('Target met') : t('{0}% to target', format.format(100 - score));
        scoreUnit.hidden = score === null;
        const offset = 100 - (score ?? 0);
        ringAnimation?.cancel();
        scoreArc.setAttribute('stroke-dashoffset', offset);

        cancelAnimationFrame(numberFrame);
        const showNumbers = progress => {
            scoreNumber.textContent = score === null ? '—' : format.format(score * progress);
            counts.forEach(({ element, count }) => { element.textContent = format.format(Math.round(count * progress)); });
        };
        if (initial && !reduce.matches) {
            showNumbers(0);
            const started = performance.now();
            const tick = now => {
                const fraction = Math.max(0, Math.min(1, (now - started) / progressMotion.duration));
                showNumbers(1 - (1 - fraction) ** 3);
                if (fraction < 1) numberFrame = requestAnimationFrame(tick);
            };
            numberFrame = requestAnimationFrame(tick);
            ringAnimation = scoreArc.animate([{ strokeDashoffset: '100' }, { strokeDashoffset: String(offset) }], progressMotion);
            root.querySelectorAll('[data-site-fill], .site-objective progress').forEach(bar =>
                bar.animate([{ transform: 'scaleX(0)' }, { transform: 'scaleX(1)' }], progressMotion));
        } else {
            showNumbers(1);
        }

        fade?.cancel();
        if (animate && !reduce.matches) {
            const panel = count ? lists.find(list => !list.hidden) : empty;
            fade = panel.animate([{ opacity: .55 }, { opacity: 1 }], { duration: 180, easing: 'ease-out' });
        }
    }

    root.addEventListener('click', event => {
        const button = event.target.closest('[data-site-status], [data-site-select], [data-site-view], [data-site-clear]');
        if (button) {
            const { siteStatus, siteSelect, siteView } = button.dataset;
            if (siteStatus) status = status === siteStatus ? 'all' : siteStatus;
            if (siteSelect) site = site === siteSelect ? '' : siteSelect;
            if (siteView) view = siteView;
            if (button.hasAttribute('data-site-clear')) {
                site = '';
                status = 'all';
                search.value = '';
                search.focus();
            }
            render(true);
            return;
        }
        const row = event.target.closest('article.site-objective');
        if (row && !event.target.closest('a,button,input,summary')) row.querySelector('[data-kpi-drawer]').click();
    });

    search.addEventListener('input', () => render(true));
    root.querySelector('[data-site-filters]').addEventListener('submit', event => {
        event.preventDefault();
        render(true);
    });
    const loadCycle = () => {
        const url = new URL(location.href);
        if (cycle.value) url.searchParams.set('CycleFilter', cycle.value);
        else url.searchParams.delete('CycleFilter');
        url.searchParams.delete('PageNumber');
        url.searchParams.delete('Mode');
        if (search.value) url.searchParams.set('Search', search.value);
        else url.searchParams.delete('Search');
        root.querySelector('.site-loading').hidden = false;
        root.setAttribute('aria-busy', 'true');
        clearTimeout(loadTimer);
        loadTimer = setTimeout(() => { root.querySelector('.site-load-error').hidden = false; }, 10000);
        location.assign(url);
    };
    cycle.addEventListener('change', loadCycle);
    root.querySelector('[data-site-retry]').addEventListener('click', loadCycle);
    window.addEventListener('pageshow', () => {
        clearTimeout(loadTimer);
        root.removeAttribute('aria-busy');
        root.querySelector('.site-loading').hidden = true;
        root.querySelector('.site-load-error').hidden = true;
    });

    groups.forEach(group => {
        const summary = group.querySelector('summary');
        const body = group.querySelector('.site-group-body');
        let animation;
        let expanded = group.open;
        group.addEventListener('toggle', () => {
            if (!animation) expanded = group.open;
            summary.setAttribute('aria-expanded', String(expanded));
        });
        summary.addEventListener('click', event => {
            if (reduce.matches && !animation) return;
            event.preventDefault();
            const currentHeight = group.open ? body.getBoundingClientRect().height : 0;
            animation?.cancel();
            expanded = !expanded;
            summary.setAttribute('aria-expanded', String(expanded));
            group.open = true;
            if (reduce.matches) {
                animation = null;
                group.open = expanded;
                return;
            }
            const height = expanded ? body.getBoundingClientRect().height : 0;
            animation = body.animate(
                [{ height: currentHeight + 'px', overflow: 'hidden' }, { height: height + 'px', overflow: 'hidden' }],
                { duration: 220, easing: 'ease-out' });
            animation.onfinish = () => {
                animation = null;
                group.open = expanded;
            };
        });
    });

    root.addEventListener('submit', event => {
        if (event.submitter?.value === 'objective-progress') {
            sessionStorage.setItem('site-kpi-updated', event.target.querySelector('input[name="Input.Id"]').value);
        }
    });
    const updated = sessionStorage.getItem('site-kpi-updated');
    if (updated) {
        sessionStorage.removeItem('site-kpi-updated');
        const dialog = document.getElementById('site-kpi-' + updated);
        if (dialog && page.querySelector('.company-alert') && !page.querySelector('.appraisal-error')?.textContent.trim()) {
            dialog.showModal();
            dialog.querySelector('h2')?.focus();
            if (!reduce.matches && dialog.querySelector('[data-kpi-status="met"]'))
                dialog.animate([{ opacity: .5, transform: 'scale(.97)' }, { opacity: 1, transform: 'scale(1)' }], motion);
        }
    }
    const navbar = document.querySelector('.dashboard-topbar');
    const sticky = root.querySelector('[data-site-sticky]');
    const resize = new ResizeObserver(() => {
        page.style.setProperty('--topbar-h', (navbar?.getBoundingClientRect().height || 80) + 'px');
        page.style.setProperty('--site-filter-h', sticky.offsetHeight + 'px');
    });
    if (navbar) resize.observe(navbar);
    resize.observe(sticky);
    document.addEventListener('hrms:page-ready', function disconnectWhenReplaced() {
        if (root.isConnected) return;
        resize.disconnect();
        document.removeEventListener('hrms:page-ready', disconnectWhenReplaced);
    });
    render(false, true);
})();
