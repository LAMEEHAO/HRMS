(() => {
    const STORAGE_KEY = "hrms.lms.player.outlineCollapsed";

    function readCollapsedState() {
        try {
            return window.localStorage.getItem(STORAGE_KEY) === "1";
        } catch {
            return false;
        }
    }

    function writeCollapsedState(collapsed) {
        try {
            window.localStorage.setItem(STORAGE_KEY, collapsed ? "1" : "0");
        } catch {
            // Storage may be restricted in private/embedded contexts.
        }
    }

    function syncDesktopState(wrap, outlineButtons, collapsed) {
        wrap.classList.toggle("is-outline-collapsed", collapsed);
        for (const btn of outlineButtons) {
            btn.setAttribute("aria-expanded", collapsed ? "false" : "true");
            btn.classList.toggle("is-collapsed", collapsed);
            const labelEl = btn.querySelector("[data-player-outline-label]");
            if (labelEl) {
                const showLabel = btn.dataset.labelShow || "Show Modules";
                const hideLabel = btn.dataset.labelHide || "Hide Modules";
                labelEl.textContent = collapsed ? showLabel : hideLabel;
            }
        }
    }

    function syncMobileState(wrap, mobileBtn, open) {
        wrap.classList.toggle("is-mobile-outline-open", open);
        if (mobileBtn) {
            mobileBtn.setAttribute("aria-expanded", open ? "true" : "false");
        }
    }

    function initPlayerOutline() {
        const wrap = document.querySelector("[data-player-wrap]");
        if (!wrap || wrap.dataset.playerInit === "1") return;
        wrap.dataset.playerInit = "1";

        const outlineButtons = [...document.querySelectorAll("[data-player-outline-toggle]")];
        const mobileBtn = document.querySelector("[data-player-mobile-toggle]");
        const desktopQuery = window.matchMedia("(min-width: 960px)");

        let desktopCollapsed = readCollapsedState();
        let mobileOpen = false;

        syncDesktopState(wrap, outlineButtons, desktopCollapsed);
        syncMobileState(wrap, mobileBtn, mobileOpen);

        for (const btn of outlineButtons) {
            btn.addEventListener("click", () => {
                desktopCollapsed = !wrap.classList.contains("is-outline-collapsed");
                writeCollapsedState(desktopCollapsed);
                syncDesktopState(wrap, outlineButtons, desktopCollapsed);
            });
        }

        if (mobileBtn) {
            mobileBtn.addEventListener("click", () => {
                mobileOpen = !wrap.classList.contains("is-mobile-outline-open");
                syncMobileState(wrap, mobileBtn, mobileOpen);
            });
        }

        const handleBreakpoint = () => {
            if (desktopQuery.matches) {
                syncDesktopState(wrap, outlineButtons, desktopCollapsed);
            } else {
                syncMobileState(wrap, mobileBtn, mobileOpen);
            }
        };

        if (typeof desktopQuery.addEventListener === "function") {
            desktopQuery.addEventListener("change", handleBreakpoint);
        }
    }

    window.toggleOutlineSidebar = function () {
        const wrap = document.querySelector("[data-player-wrap]");
        if (!wrap) return;
        if (window.matchMedia("(min-width: 960px)").matches) {
            document.querySelector("[data-player-outline-toggle]")?.click();
        } else {
            document.querySelector("[data-player-mobile-toggle]")?.click();
        }
    };

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initPlayerOutline, { once: true });
    } else {
        initPlayerOutline();
    }
})();
