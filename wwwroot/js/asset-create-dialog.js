(() => {
    const dialog = document.querySelector("[data-asset-create-dialog]");
    if (!dialog || typeof dialog.showModal !== "function" || dialog.dataset.initialized) return;
    dialog.dataset.initialized = "true";

    const content = dialog.querySelector("[data-asset-create-content]");
    const notice = dialog.querySelector("[data-asset-create-notice]");
    const close = dialog.querySelector(".asset-create-header button");
    const title = dialog.querySelector("h2");
    const defaultTitle = title.textContent;
    let trigger;
    let loading;
    let saving = false;
    let refreshOnClose = false;

    function announce(message = "") {
        notice.textContent = message;
        notice.hidden = !message;
    }

    async function showForm(response, { invalid = false, signal } = {}) {
        const body = new DOMParser().parseFromString(await response.text(), "text/html");
        const panel = body.querySelector("[data-asset-action-panel], [data-asset-create-form]");
        if (!panel) throw new Error("Asset form is unavailable.");
        if (!dialog.open || signal?.aborted) return;
        content.replaceChildren(panel);
        announce();
        if (panel.dataset.clearanceSaved === "true") {
            refreshOnClose = true;
            close.focus();
            return;
        }
        const target = invalid
            ? panel.querySelector(".input-validation-error, .validation-summary-errors")
            : panel.querySelector('[name="Input.Name"], input:not([type=hidden]), select, textarea');
        if (target?.matches(".validation-summary-errors")) target.tabIndex = -1;
        target?.focus({ preventScroll: !invalid });
    }

    async function loadAssetPanel(url) {
        loading?.abort();
        url.searchParams.set("AssetModal", "true");
        content.replaceChildren();
        announce(notice.dataset.loading);
        close.focus();
        const request = new AbortController();
        loading = request;
        try {
            const response = await fetch(url, { signal: request.signal });
            if (!response.ok) throw new Error("Could not load asset form.");
            await showForm(response, { signal: request.signal });
        } catch {
            if (!request.signal.aborted) announce(notice.dataset.error);
        }
    }

    const assetsPage = document.querySelector("[data-assets-page]");
    assetsPage?.addEventListener("click", (event) => {
        const link = event.target.closest("[data-asset-create-open]");
        if (!link || !dialog.isConnected || event.defaultPrevented || event.button !== 0
            || event.metaKey || event.ctrlKey || event.altKey || event.shiftKey) return;
        event.preventDefault();
        if (dialog.open) return;
        const menu = link.closest(".ar-menu");
        trigger = menu?.parentElement.querySelector(".ar-more") ?? link;
        if (menu?.matches(":popover-open")) menu.hidePopover();
        title.textContent = link.dataset.assetCreateOpen || defaultTitle;
        const url = new URL(link.hasAttribute("data-asset-new") ? dialog.dataset.assetCreateUrl : link.href, window.location.origin);
        dialog.showModal();
        void loadAssetPanel(url);
    });

    dialog.addEventListener("click", (event) => {
        const step = event.target.closest("[data-asset-dialog-step]");
        if (step && !event.defaultPrevented && event.button === 0 && !event.metaKey
            && !event.ctrlKey && !event.altKey && !event.shiftKey) {
            event.preventDefault();
            if (step.dataset.assetDialogStep) title.textContent = step.dataset.assetDialogStep;
            void loadAssetPanel(new URL(step.href));
            return;
        }
        if (!event.target.closest("[data-asset-create-close]")) return;
        event.preventDefault();
        if (!saving) dialog.close();
    });
    dialog.addEventListener("cancel", (event) => {
        if (saving) event.preventDefault();
    });
    dialog.addEventListener("close", () => {
        loading?.abort();
        content.replaceChildren();
        if (refreshOnClose) {
            window.location.reload();
            return;
        }
        trigger?.focus();
    });

    dialog.addEventListener("submit", async (event) => {
        const form = event.target;
        if (form.matches("[data-asset-picker-search]")) {
            event.preventDefault();
            const url = new URL(form.action);
            url.search = new URLSearchParams(new FormData(form));
            await loadAssetPanel(url);
            return;
        }
        if (event.defaultPrevented || !form.matches("[data-asset-create-form]")) return;
        event.preventDefault();
        if (saving) return;
        saving = true;
        announce();
        const submit = event.submitter || form.querySelector("[type=submit]");
        const fields = new FormData(form, event.submitter);
        const cancel = form.querySelector("button[data-asset-create-close]");
        const idle = form.querySelector("[data-asset-create-idle]");
        const progress = form.querySelector("[data-asset-create-saving]");
        close.disabled = true;
        if (submit) submit.disabled = true;
        if (cancel) cancel.disabled = true;
        if (idle) idle.hidden = true;
        if (progress) progress.hidden = false;
        form.setAttribute("aria-busy", "true");

        try {
            const response = await fetch(form.getAttribute("action") || window.location.href, { method: "POST", body: fields });
            if (!response.ok || response.redirected) throw new Error("Could not save asset.");
            if (response.headers.get("Content-Type")?.includes("application/json")) {
                const { url } = await response.json();
                if (typeof url !== "string" || !url) throw new Error("Missing destination.");
                const destination = new URL(url, window.location.origin);
                if (destination.origin !== window.location.origin) throw new Error("Invalid destination.");
                window.location.assign(destination);
                return;
            }
            await showForm(response, { invalid: true });
        } catch {
            announce(notice.dataset.saveError);
        } finally {
            saving = false;
            close.disabled = false;
            if (submit) submit.disabled = false;
            if (cancel) cancel.disabled = false;
            if (idle) idle.hidden = false;
            if (progress) progress.hidden = true;
            form.removeAttribute("aria-busy");
        }
    });
})();
