(() => {
    const dialog = document.querySelector("[data-asset-create-dialog]");
    if (!dialog || typeof dialog.showModal !== "function" || dialog.dataset.initialized) return;
    dialog.dataset.initialized = "true";

    const content = dialog.querySelector("[data-asset-create-content]");
    const notice = dialog.querySelector("[data-asset-create-notice]");
    const copyToastRegion = dialog.querySelector("[data-asset-copy-toasts]");
    const close = dialog.querySelector(".asset-create-header button");
    const title = dialog.querySelector("h2");
    const defaultTitle = title.textContent;
    let trigger;
    let loading;
    let opening = false;
    let saving = false;
    let refreshOnClose = false;
    let copyToast;
    const copyTimers = new WeakMap();

    function announce(message = "") {
        notice.textContent = message;
        notice.hidden = !message;
    }

    async function showForm(response, { invalid = false, signal, openWhenReady = false } = {}) {
        const body = new DOMParser().parseFromString(await response.text(), "text/html");
        const panel = body.querySelector("[data-asset-action-panel], [data-asset-create-form]");
        if (!panel) throw new Error("Asset form is unavailable.");
        if ((!dialog.open && !openWhenReady) || !dialog.isConnected || signal?.aborted) return;
        content.replaceChildren(panel);
        announce();
        for (const photo of panel.querySelectorAll(".asset-detail-avatar img")) {
            photo.addEventListener("error", () => { photo.hidden = true; });
            if (photo.complete && photo.naturalWidth === 0) photo.hidden = true;
        }
        if (openWhenReady) dialog.showModal();
        if (panel.dataset.clearanceSaved === "true") {
            refreshOnClose = true;
            close.focus();
            return;
        }
        const target = invalid
            ? panel.querySelector(".input-validation-error, .validation-summary-errors")
            : panel.querySelector('[data-asset-initial-focus="true"]')
                || panel.querySelector('[name="Input.Name"]:not([type=hidden]), input:not([type=hidden]), select, textarea');
        if (target?.matches(".validation-summary-errors")) target.tabIndex = -1;
        target?.focus({ preventScroll: !invalid });
    }

    async function loadAssetPanel(url, openWhenReady = false, details = false) {
        loading?.abort();
        copyToast?.dismiss();
        dialog.classList.toggle("asset-details-dialog", details);
        dialog.toggleAttribute("data-asset-loading", details);
        url.searchParams.set("AssetModal", "true");
        content.replaceChildren();
        if (!openWhenReady) {
            announce(notice.dataset.loading);
            close.focus();
        }
        const request = new AbortController();
        loading = request;
        try {
            const response = await fetch(url, { signal: request.signal });
            if (!response.ok) throw new Error("Could not load asset form.");
            await showForm(response, { signal: request.signal, openWhenReady });
        } catch {
            if (!request.signal.aborted && dialog.isConnected) {
                announce(notice.dataset.error);
                if (openWhenReady && !dialog.open) dialog.showModal();
            }
        } finally {
            if (loading === request) dialog.removeAttribute("data-asset-loading");
        }
    }

    const assetsPage = document.querySelector("[data-assets-page]");
    assetsPage?.addEventListener("click", (event) => {
        const link = event.target.closest("[data-asset-create-open]");
        if (!link || !dialog.isConnected || event.defaultPrevented || event.button !== 0
            || event.metaKey || event.ctrlKey || event.altKey || event.shiftKey) return;
        event.preventDefault();
        if (dialog.open || opening) return;
        const menu = link.closest(".ar-menu");
        trigger = menu?.parentElement.querySelector(".ar-more") ?? link;
        if (menu?.matches(":popover-open")) menu.hidePopover();
        title.textContent = link.dataset.assetCreateOpen || defaultTitle;
        dialog.classList.toggle("asset-dialog-compact", link.hasAttribute("data-asset-dialog-compact"));
        const url = new URL(link.hasAttribute("data-asset-new") ? dialog.dataset.assetCreateUrl : link.href, window.location.origin);
        if (dialog.matches(".asset-category-dialog, .asset-dialog-compact")) {
            opening = true;
            trigger.setAttribute("aria-busy", "true");
            void loadAssetPanel(url, true).finally(() => {
                opening = false;
                trigger.removeAttribute("aria-busy");
            });
        } else {
            dialog.showModal();
            void loadAssetPanel(url, false, link.hasAttribute("data-asset-detail-open"));
        }
    });

    let startedOnBackdrop = false;
    function clickedBackdrop(event) {
        if (event.target !== dialog) return false;
        const bounds = dialog.getBoundingClientRect();
        return event.clientX < bounds.left || event.clientX > bounds.right
            || event.clientY < bounds.top || event.clientY > bounds.bottom;
    }
    dialog.addEventListener("pointerdown", event => { startedOnBackdrop = clickedBackdrop(event); });
    dialog.addEventListener("click", async (event) => {
        if (dialog.classList.contains("asset-details-dialog") && startedOnBackdrop && clickedBackdrop(event) && !saving) {
            dialog.close();
            return;
        }
        const copy = event.target.closest("[data-asset-copy]");
        if (copy) {
            let copied;
            try {
                await navigator.clipboard.writeText(copy.dataset.assetCopy);
                copied = true;
            } catch {
                copied = false;
            }
            if (!dialog.open || !copy.isConnected) return;
            clearTimeout(copyTimers.get(copy));
            copy.toggleAttribute("data-copied", copied);
            copyToast?.dismiss();
            copyToast = window.hrmsToast?.show({
                message: copied ? copy.dataset.copySuccess : copy.dataset.copyError,
                type: copied ? "success" : "error",
                target: copyToastRegion
            });
            copyTimers.set(copy, setTimeout(() => {
                copy.removeAttribute("data-copied");
                copyTimers.delete(copy);
            }, 1400));
            return;
        }
        const step = event.target.closest("[data-asset-dialog-step]");
        if (step && !event.defaultPrevented && event.button === 0 && !event.metaKey
            && !event.ctrlKey && !event.altKey && !event.shiftKey) {
            event.preventDefault();
            if (saving) return;
            if (step.dataset.assetDialogStep) title.textContent = step.dataset.assetDialogStep;
            dialog.classList.toggle("asset-dialog-compact", step.hasAttribute("data-asset-dialog-compact"));
            void loadAssetPanel(new URL(step.href), false, step.hasAttribute("data-asset-detail-open"));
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
        copyToast?.dismiss();
        startedOnBackdrop = false;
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
        let returningToDetails = false;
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
                const { url, showDetails } = await response.json();
                if (typeof url !== "string" || !url) throw new Error("Missing destination.");
                const destination = new URL(url, window.location.origin);
                if (destination.origin !== window.location.origin) throw new Error("Invalid destination.");
                if (showDetails) {
                    returningToDetails = true;
                    title.textContent = notice.dataset.detailsTitle;
                    await loadAssetPanel(destination, false, true);
                    return;
                }
                window.location.assign(destination);
                return;
            }
            await showForm(response, { invalid: true });
        } catch {
            announce(notice.dataset.saveError);
        } finally {
            saving = false;
            close.disabled = false;
            if (returningToDetails) close.focus({ preventScroll: true });
            if (submit) submit.disabled = false;
            if (cancel) cancel.disabled = false;
            if (idle) idle.hidden = false;
            if (progress) progress.hidden = true;
            form.removeAttribute("aria-busy");
        }
    });
})();
