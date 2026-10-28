(() => {
    'use strict';
    // Side panels for Payroll, Leave and Approvals.
    //
    // Every former pop-up is now an <aside data-module-panel> that lives inside a
    // .company-workspace next to the list card (the System Parameter Setup pattern). The pages keep
    // their own open/close code (style.display, .show, hidden, .is-open ...). This script only watches
    // the panel, and docks / undocks the workspace column so the panel sits on the right of the list.
    if (window.hrmsModulePanels) return;

    const panels = new Set();
    const compact = window.matchMedia('(max-width: 1180px)');

    const isOpen = panel => !panel.hidden && window.getComputedStyle(panel).display !== 'none';

    function sync(panel) {
        const workspace = panel.closest('.company-workspace');
        if (!workspace) return;
        const open = [...workspace.querySelectorAll('[data-module-panel]')].some(isOpen);
        workspace.classList.toggle('editor-open', open);
        const wasOpen = panel.dataset.moduleOpen === 'true';
        const nowOpen = isOpen(panel);
        panel.dataset.moduleOpen = String(nowOpen);
        if (nowOpen && !wasOpen) {
            document.dispatchEvent(new CustomEvent('hrms:module-panel-open', { detail: { id: panel.id } }));
            // On narrow screens the panel is stacked under the list, so bring it into view.
            if (compact.matches) panel.scrollIntoView({ block: 'nearest', behavior: 'smooth' });
        }
        if (!nowOpen && wasOpen) {
            document.dispatchEvent(new CustomEvent('hrms:module-panel-close', { detail: { id: panel.id } }));
        }
    }

    function bind(panel) {
        if (panels.has(panel)) return;
        panels.add(panel);
        new MutationObserver(() => sync(panel))
            .observe(panel, { attributes: true, attributeFilter: ['class', 'style', 'hidden'] });
        sync(panel);
    }

    function scan() {
        for (const panel of [...panels]) if (!panel.isConnected) panels.delete(panel);
        document.querySelectorAll('[data-module-panel]').forEach(bind);
    }

    // Panels marked data-module-panel="auto" have no page script of their own: a trigger with
    // data-module-panel-open="#panel-id" shows them and any [data-module-panel-close] inside hides them.
    document.addEventListener('click', event => {
        const opener = event.target.closest('[data-module-panel-open]');
        if (opener) {
            const panel = document.querySelector(opener.dataset.modulePanelOpen);
            if (panel) {
                event.preventDefault();
                panel.hidden = false;
                panel.querySelector('input:not([type="hidden"]):not([disabled]), select, textarea')?.focus({ preventScroll: true });
            }
            return;
        }
        const closer = event.target.closest('[data-module-panel-close]');
        const panel = closer?.closest('[data-module-panel]');
        if (panel && panel.dataset.modulePanel === 'auto') {
            event.preventDefault();
            panel.hidden = true;
        }
    });

    // Escape closes the open panel through its own close control, so the page's close logic runs.
    document.addEventListener('keydown', event => {
        if (event.key !== 'Escape' || event.defaultPrevented) return;
        const open = [...panels].filter(p => p.isConnected && isOpen(p)).pop();
        const close = open?.querySelector('[data-module-panel-close]');
        if (close) { event.preventDefault(); close.click(); }
    });

    document.addEventListener('hrms:page-ready', scan);
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', scan);
    else scan();
    window.hrmsModulePanels = { scan };
})();
