(() => {
    const root = document.querySelector('[data-my-review]');
    if (!root || root.dataset.ready) return;
    root.dataset.ready = 'true';

    const tabList = root.querySelector('[data-my-tabs]');
    const tabs = [...tabList.querySelectorAll('a, button')];
    const panels = [...root.querySelectorAll('[data-my-panel]')];
    const indicator = tabList.querySelector('.my-detail-tab-indicator');
    const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)');
    let selected;

    function panelFor(hash) {
        if (!hash) return null;
        const target = document.getElementById(hash.slice(1));
        return target?.closest('[data-my-panel]') ?? null;
    }

    function positionIndicator() {
        if (!selected?.isConnected) return;
        indicator.style.width = `${selected.offsetWidth}px`;
        indicator.style.height = `${selected.offsetHeight}px`;
        indicator.style.transform = `translate(${selected.offsetLeft}px, ${selected.offsetTop}px)`;
    }

    function select(panel, animate = true) {
        if (!panel) return;
        const next = tabs.find(tab => tab.hash === `#${panel.id}`);
        if (!next || next === selected) return;
        selected = next;
        for (const tab of tabs) {
            tab.setAttribute('aria-selected', String(tab === next));
            tab.tabIndex = tab === next ? 0 : -1;
        }
        for (const item of panels) item.hidden = item !== panel;
        positionIndicator();
        if (animate && !reducedMotion.matches) {
            panel.animate([{ opacity: .6, transform: 'translateY(4px)' }, { opacity: 1, transform: 'none' }],
                { duration: 180, easing: 'ease-out' });
        }
    }

    tabList.setAttribute('role', 'tablist');
    for (const tab of tabs) {
        tab.setAttribute('role', 'tab');
        if (tab.hash) tab.setAttribute('aria-controls', tab.hash.slice(1));
    }
    for (const panel of panels) {
        panel.setAttribute('role', 'tabpanel');
        panel.setAttribute('aria-labelledby', panel.id.replace('my-panel-', 'my-tab-'));
    }
    select(panelFor(location.hash) ?? document.getElementById(`my-panel-${root.dataset.defaultTab}`) ?? panels[0], false);
    requestAnimationFrame(() => indicator.classList.add('is-ready'));

    const dialog = root.querySelector('[data-my-goals-dialog]');
    dialog?.querySelector('[data-my-dismiss]').addEventListener('click', () => dialog.close());
    root.addEventListener('click', event => {
        if (event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
        if (event.target.closest('[data-my-confirm]') && dialog && !dialog.open) {
            event.preventDefault();
            dialog.showModal();
            return;
        }
        const link = event.target.closest('[data-my-tab-link]');
        const panel = link && panelFor(link.hash);
        if (!panel) return;
        event.preventDefault();
        select(panel);
        history.replaceState(history.state, '', link.hash);
        if (!tabList.contains(link)) {
            const target = document.getElementById(link.hash.slice(1));
            target.scrollIntoView({ block: 'start', behavior: reducedMotion.matches ? 'instant' : 'smooth' });
            const focusTarget = target.matches('form') ? target.querySelector('textarea,button') : selected;
            focusTarget?.focus({ preventScroll: true });
        }
    });

    tabList.addEventListener('keydown', event => {
        const index = tabs.indexOf(event.target);
        if (index < 0) return;
        if (event.key === ' ' && event.target.matches('a')) {
            event.preventDefault();
            event.target.click();
        }
        const direction = getComputedStyle(tabList).direction === 'rtl' ? -1 : 1;
        const offset = event.key === 'ArrowRight' ? direction : event.key === 'ArrowLeft' ? -direction : 0;
        const next = event.key === 'Home' ? tabs[0] : event.key === 'End' ? tabs.at(-1) :
            offset ? tabs[(index + offset + tabs.length) % tabs.length] : null;
        if (next) {
            event.preventDefault();
            next.focus({ preventScroll: true });
            if (next.matches('a')) next.click();
        }
    });
    const resize = new ResizeObserver(positionIndicator);
    resize.observe(tabList);
    document.addEventListener('hrms:page-ready', function disconnect() {
        if (root.isConnected) return;
        resize.disconnect();
        document.removeEventListener('hrms:page-ready', disconnect);
    });
})();
