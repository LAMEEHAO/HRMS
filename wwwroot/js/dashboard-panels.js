(() => {
    'use strict';
    if (window.hrmsHeaderPanels) return;
    const roots = [...document.querySelectorAll('[data-header-panel-root]')];
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)');
    const timers = new Map();
    let active = null;
    const panelOf = root => root.querySelector('[data-header-panel]');
    const toggleOf = root => root.querySelector('[data-header-panel-toggle]');
    function close(root = active, restoreFocus = false) {
        if (!root) return;
        const panel = panelOf(root);
        clearTimeout(timers.get(root));
        toggleOf(root).setAttribute('aria-expanded', 'false');
        panel.inert = true;
        panel.classList.add('is-closing');
        if (active === root) active = null;
        if (restoreFocus) toggleOf(root).focus({ preventScroll: true });
        const hide = () => { panel.hidden = true; panel.classList.remove('is-closing'); timers.delete(root); };
        if (reduced.matches) hide(); else timers.set(root, setTimeout(hide, 140));
    }
    function open(root) {
        if (active && active !== root) close(active);
        const panel = panelOf(root);
        clearTimeout(timers.get(root)); timers.delete(root);
        panel.classList.remove('is-closing'); panel.hidden = false; panel.inert = false;
        active = root;
        toggleOf(root).setAttribute('aria-expanded', 'true');
        panel.focus({ preventScroll: true });
        document.dispatchEvent(new CustomEvent('hrms:panel-open', { detail: { id: panel.id } }));
    }
    function updateHelp() {
        const source = document.querySelector('[data-dashboard-help-content]');
        const target = document.querySelector('[data-help-panel-content]');
        if (source && target) target.replaceChildren(source.content.cloneNode(true));
    }
    for (const root of roots) {
        toggleOf(root).addEventListener('click', () => active === root ? close(root) : open(root));
        root.querySelector('[data-header-panel-close]')?.addEventListener('click', () => close(root, true));
    }
    document.addEventListener('click', event => { if (active && !active.contains(event.target)) close(); });
    document.addEventListener('keydown', event => {
        if (event.key === 'Escape' && active) { event.preventDefault(); close(active, true); }
    });
    // Non-modal panels do not trap Tab. Dismiss once keyboard focus leaves them.
    document.addEventListener('focusin', event => { if (active && !active.contains(event.target)) close(); });
    document.addEventListener('hrms:page-ready', () => { close(); updateHelp(); });
    window.addEventListener('pagehide', () => { for (const root of roots) { close(root); clearTimeout(timers.get(root)); panelOf(root).hidden = true; } });
    window.hrmsHeaderPanels = { close, updateHelp };
    updateHelp();
})();
