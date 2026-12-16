(() => {
    const root = document.querySelector('[data-staff-review]');
    if (!root || root.dataset.ready) return;
    root.dataset.ready = 'true';

    const reduce = matchMedia('(prefers-reduced-motion: reduce)');
    const tabList = root.querySelector('[data-staff-review-tabs]');
    const tabs = [...tabList.querySelectorAll('a')];
    const panels = [...root.querySelectorAll('[data-staff-review-panel]')];
    const indicator = tabList.querySelector('.staff-review-indicator');
    let current;

    function positionIndicator() {
        if (!current?.isConnected) return;
        const tab = current.getBoundingClientRect();
        indicator.style.transform = `translateX(${tab.left - tabList.getBoundingClientRect().left - tabList.clientLeft}px)`;
        indicator.style.width = `${tab.width}px`;
    }

    function select(tab, { focus = false, animate = true } = {}) {
        current = tab;
        for (const item of tabs) {
            item.setAttribute('aria-selected', String(item === tab));
            item.tabIndex = item === tab ? 0 : -1;
        }
        for (const panel of panels) panel.hidden = `#${panel.id}` !== tab.hash;
        positionIndicator();
        if (focus) tab.focus({ preventScroll: true });
        if (animate && !reduce.matches) {
            panels.find(panel => !panel.hidden)?.animate(
                [{ opacity: .55, transform: 'translateY(3px)' }, { opacity: 1, transform: 'translateY(0)' }],
                { duration: 160, easing: 'ease-out' });
        }
    }

    tabList.setAttribute('role', 'tablist');
    for (const tab of tabs) {
        tab.setAttribute('role', 'tab');
        tab.setAttribute('aria-controls', tab.hash.slice(1));
    }
    for (const panel of panels) {
        panel.setAttribute('role', 'tabpanel');
        panel.tabIndex = 0;
    }
    select(tabs.find(tab => tab.hash === location.hash) ??
        tabs.find(tab => tab.hash === `#staff-${root.dataset.defaultTab}`) ?? tabs[0], { animate: false });
    requestAnimationFrame(() => indicator.classList.add('is-ready'));

    root.addEventListener('click', event => {
        const link = event.target.closest('[data-staff-review-tab-link]');
        const tab = link && tabs.find(item => item.hash === link.hash);
        if (!tab || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
        event.preventDefault();
        select(tab, { focus: link !== tab });
        history.replaceState(history.state, '', tab.hash);
        if (link !== tab) tabList.scrollIntoView({ block: 'nearest' });
    });

    tabList.addEventListener('keydown', event => {
        if (!['ArrowLeft', 'ArrowRight', 'Home', 'End', ' '].includes(event.key)) return;
        event.preventDefault();
        if (event.key === ' ') { current.click(); return; }
        const direction = getComputedStyle(tabList).direction === 'rtl' ? -1 : 1;
        const index = tabs.indexOf(current);
        const movement = event.key === 'ArrowRight' ? direction : -direction;
        const next = event.key === 'Home' ? tabs[0] : event.key === 'End' ? tabs.at(-1) :
            tabs[(index + movement + tabs.length) % tabs.length];
        next.click();
        next.focus({ preventScroll: true });
    });

    const dialog = root.querySelector('[data-staff-manage-dialog]');
    if (dialog) {
        root.querySelector('[data-staff-manage]')?.addEventListener('click', () => dialog.showModal());
        dialog.addEventListener('click', event => { if (event.target === dialog) dialog.close(); });
    }

    const historyToggle = root.querySelector('[data-staff-history]');
    if (historyToggle) {
        const earlier = [...root.querySelectorAll('.staff-history-earlier')];
        earlier.forEach(item => { item.hidden = true; });
        historyToggle.hidden = false;
        historyToggle.addEventListener('click', () => {
            const expand = historyToggle.getAttribute('aria-expanded') === 'false';
            historyToggle.setAttribute('aria-expanded', String(expand));
            historyToggle.textContent = expand ? historyToggle.dataset.hide : historyToggle.dataset.show;
            earlier.forEach(item => { item.hidden = !expand; });
        });
    }

    const hero = root.querySelector('[data-staff-hero]');
    const mini = root.querySelector('[data-staff-mini]');
    const observer = new IntersectionObserver(([entry]) => {
        mini.hidden = entry.isIntersecting || entry.boundingClientRect.bottom > 100;
    }, { rootMargin: '-85px 0px 0px 0px' });
    observer.observe(hero);
    const resize = new ResizeObserver(positionIndicator);
    resize.observe(tabList);
    document.addEventListener('hrms:page-ready', () => {
        if (!root.isConnected) {
            observer.disconnect();
            resize.disconnect();
        }
    }, { once: true });

    if (reduce.matches) return;
    const arc = root.querySelector('.staff-score-arc');
    arc?.animate([{ strokeDashoffset: 100 }, { strokeDashoffset: arc.getAttribute('stroke-dashoffset') }],
        { duration: 340, easing: 'ease-out' });
    const counts = [...root.querySelectorAll('[data-staff-review-count]')];
    const format = new Intl.NumberFormat(document.documentElement.lang || undefined, { maximumFractionDigits: 2 });
    const started = performance.now();
    function countUp(now) {
        if (!root.isConnected) return;
        const progress = Math.min(1, (now - started) / 320);
        const eased = 1 - (1 - progress) ** 3;
        counts.forEach(count => { count.textContent = format.format(Number(count.dataset.staffReviewCount) * eased); });
        if (progress < 1) requestAnimationFrame(countUp);
    }
    requestAnimationFrame(countUp);
})();
