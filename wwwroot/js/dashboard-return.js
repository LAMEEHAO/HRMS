(() => {
    const shell = document.querySelector("[data-dashboard-shell]");
    const button = shell?.querySelector("[data-dashboard-back]");
    if (!shell || window.hrmsReturn) return;
    const context = shell.dataset.navigationContext;
    const fallback = button?.href || location.href;
    const backLabel = button?.getAttribute("aria-label");
    const key = "hrms-dashboard-departure";
    let previous = null;
    let returnInProgress;
    let rollbackUrl;
    const routeRoots = new Set(["dashboard", "learning", "payroll", "leave", "approvals", "accounting"]);
    const identityKeys = new Set(["id", "mode", "handler", "editid", "employeeid", "courseid", "certificateid", "documentid", "reviewid"]);

    function workspaceUrl(value) {
        if (!value) return null;
        let url;
        try { url = new URL(value, location.href); } catch { return null; }
        const root = url.pathname.split("/")[1].toLowerCase();
        if (url.origin !== location.origin || url.protocol !== location.protocol || !routeRoots.has(root)) return null;
        return url;
    }

    function matchesDestination(previousUrl, fallbackUrl) {
        if (previousUrl.pathname.toLowerCase().replace(/\/$/, "") !== fallbackUrl.pathname.toLowerCase().replace(/\/$/, "")) return false;
        const identity = url => [...url.searchParams]
            .map(([name, value]) => [name.toLowerCase(), value])
            .filter(([name, value]) => identityKeys.has(name) && value !== "")
            .sort();
        return JSON.stringify(identity(previousUrl)) === JSON.stringify(identity(fallbackUrl));
    }

    function withoutAnchor(url) {
        const copy = new URL(url);
        copy.hash = "";
        return copy.href;
    }

    function nativeSource() {
        try {
            const raw = sessionStorage.getItem(key);
            if (!raw) return null;
            sessionStorage.removeItem(key);
            const entry = JSON.parse(raw);
            const referrer = workspaceUrl(document.referrer);
            const source = workspaceUrl(entry.url);
            if (performance.getEntriesByType("navigation")[0]?.type !== "navigate" ||
                !referrer || !source || entry.context !== context || Date.now() - entry.time > 120000 ||
                withoutAnchor(source) !== withoutAnchor(referrer)) return null;
            return { url: source.href, steps: 1 };
        } catch { return null; }
    }

    function updateLink() {
        if (!button) return;
        const pageBack = [...shell.querySelectorAll(".dashboard-page-content a[data-dashboard-return]")]
            .find(link => !link.closest("dialog, [hidden]") && link.getClientRects().length && workspaceUrl(link.href));
        button.href = previous?.url ?? pageBack?.href ?? fallback;
        button.hidden = !previous && withoutAnchor(location.href) === withoutAnchor(button.href);
        const label = previous ? backLabel : pageBack?.getAttribute("aria-label") ||
            pageBack?.textContent.trim() || button.dataset.dashboardBackFallback;
        button.setAttribute("aria-label", label);
        button.title = label;
    }

    function activate(state) {
        returnInProgress = undefined;
        const entry = state?.hrmsReturn;
        previous = entry?.context === context && workspaceUrl(entry.url) && Number.isSafeInteger(entry.steps) && entry.steps > 0
            ? { url: entry.url, steps: entry.steps } : null;
        updateLink();
    }

    function metadata(entry = previous) {
        return entry ? { ...entry, context } : null;
    }

    function saveDeparture() {
        if (!workspaceUrl(location.href)) return;
        try {
            sessionStorage.setItem(key, JSON.stringify({ url: location.href, context, time: Date.now() }));
        } catch { /* History state remains available for this document. */ }
    }

    const source = nativeSource();
    if (source && history.state?.hrmsReturn === undefined) {
        history.replaceState({ ...history.state, hrmsReturn: metadata(source) }, "");
    }
    activate(history.state);
    window.addEventListener("pageshow", () => activate(history.state));
    window.addEventListener("pagehide", saveDeparture);

    // Back links declare their fallback destination in Razor. Reuse history only when the
    // actual source represents that same destination, including any record identity.
    document.addEventListener("click", event => {
        if (event.defaultPrevented || event.button !== 0 || event.metaKey || event.altKey || event.ctrlKey || event.shiftKey) return;
        const link = event.target.closest("[data-dashboard-back], a[data-dashboard-return]");
        if (!link || link.target || link.hasAttribute("download") || !previous) return;
        const destination = workspaceUrl(link.href);
        const source = workspaceUrl(previous.url);
        if (!destination || !source || (link !== button && !matchesDestination(source, destination))) return;
        event.preventDefault();
        if (returnInProgress) return;
        returnInProgress = previous;
        history.go(-previous.steps);
    });

    function registerFilters(root, key, read, restore) {
        const lifetime = new AbortController();
        const options = { signal: lifetime.signal };
        document.addEventListener("hrms:capture-return-filters", event => {
            if (root.isConnected) event.detail[key] = read();
        }, options);
        document.addEventListener("hrms:restore-return-filters", event => {
            if (root.isConnected && Object.hasOwn(event.detail, key)) restore(event.detail[key]);
        }, options);
        document.addEventListener("hrms:page-ready", () => {
            if (!root.isConnected) lifetime.abort();
        }, options);
    }

    window.hrmsReturn = {
        activate,
        metadata,
        registerFilters,
        departure: saveDeparture,
        rollback(currentUrl) {
            if (!returnInProgress) return false;
            rollbackUrl = currentUrl;
            const steps = returnInProgress.steps;
            returnInProgress = undefined;
            history.go(steps);
            return true;
        },
        ignoreRollback(url) {
            if (url !== rollbackUrl) return false;
            rollbackUrl = undefined;
            returnInProgress = undefined;
            return true;
        },
        next(url, refinement) {
            if (refinement) return metadata(previous ? { ...previous, steps: previous.steps + 1 } : null);
            return metadata(workspaceUrl(url) ? { url, steps: 1 } : null);
        }
    };
})();
