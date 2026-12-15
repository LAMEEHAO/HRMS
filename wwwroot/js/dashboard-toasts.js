(() => {
    if (window.hrmsToast) return;

    const t = key => window.t?.(key) ?? key;
    const createRegion = parent => {
        const region = document.createElement("div");
        region.className = "hrms-toast-region";
        region.setAttribute("aria-label", t("Status messages"));
        parent.appendChild(region);
        return region;
    };
    const region = createRegion(document.body);
    const dialogRegions = new WeakMap();
    const copyTimers = new WeakMap();
    const activeByRegion = new WeakMap();
    const reduced = window.matchMedia("(prefers-reduced-motion: reduce)");

    const show = ({ message, type = "info", title, action, actionLabel = t('Try again'), target = region } = {}) => {
        message = String(message || "").trim();
        if (!message) return null;
        if (!["success", "error", "warning", "info"].includes(type)) type = "info";
        let active = activeByRegion.get(target);
        if (!active) {
            active = new Map();
            activeByRegion.set(target, active);
        }
        const key = `${type}:${message}`;
        if (active.has(key)) return active.get(key);
        const toast = document.createElement("div");
        toast.className = `hrms-toast hrms-toast-${type}`;
        toast.setAttribute("role", type === "error" ? "alert" : "status");
        toast.setAttribute("aria-atomic", "true");
        const icon = document.createElement("span");
        icon.className = "hrms-toast-icon";
        icon.setAttribute("aria-hidden", "true");
        icon.textContent = type === "success" ? "✓" : type === "info" ? "i" : "!";
        const copy = document.createElement("div");
        copy.className = "hrms-toast-copy";
        if (title) {
            const heading = document.createElement("strong");
            heading.textContent = title;
            copy.appendChild(heading);
        }
        const detail = document.createElement("p");
        detail.textContent = message; // Never render server/user text as HTML.
        copy.appendChild(detail);
        const close = document.createElement("button");
        close.type = "button";
        close.className = "hrms-toast-close";
        close.setAttribute("aria-label", t('Dismiss message'));
        close.textContent = "×";
        let timer, removalTimer, dismissed = false;
        let remaining = type === "error" || type === "warning" ? 8000 : 5000;
        let started = 0;
        let hovered = false, focused = false;
        const dismiss = () => {
            if (dismissed) return;
            dismissed = true;
            window.clearTimeout(timer);
            active.delete(key);
            toast.classList.remove("is-visible");
            const remove = () => {
                window.clearTimeout(removalTimer);
                toast.remove();
            };
            toast.addEventListener("transitionend", event => {
                if (event.target === toast && event.propertyName === "opacity") remove();
            }, { once: true });
            if (reduced.matches) remove();
            else removalTimer = window.setTimeout(remove, 250);
        };
        const pause = () => {
            window.clearTimeout(timer);
            if (started) remaining = Math.max(0, remaining - (Date.now() - started));
            started = 0;
        };
        const resume = () => {
            if (dismissed || hovered || focused || started) return;
            started = Date.now();
            timer = window.setTimeout(dismiss, remaining);
        };
        close.addEventListener("click", dismiss);
        if (action) {
            const button = document.createElement("button");
            button.type = "button";
            button.className = "hrms-toast-action";
            button.textContent = actionLabel;
            button.addEventListener("click", () => { dismiss(); action(); });
            copy.appendChild(button);
        }
        toast.addEventListener("mouseenter", () => { hovered = true; pause(); });
        toast.addEventListener("mouseleave", () => { hovered = false; resume(); });
        toast.addEventListener("focusin", () => { focused = true; pause(); });
        toast.addEventListener("focusout", event => {
            if (toast.contains(event.relatedTarget)) return;
            focused = false; resume();
        });
        toast.addEventListener("keydown", event => { if (event.key === "Escape") dismiss(); });
        toast.append(icon, copy, close);
        target.appendChild(toast);
        const handle = { dismiss };
        active.set(key, handle);
        // Limit the visible stack on small screens. Do not alter the notification inbox.
        if (active.size > 4) active.values().next().value.dismiss();
        // Give the initial off-screen style one painted frame before entering.
        window.requestAnimationFrame(() => window.requestAnimationFrame(() => {
            if (!dismissed) { toast.classList.add("is-visible"); resume(); }
        }));
        return handle;
    };

    const selectors = [
        "[data-toast]", ".company-alert.success", ".company-alert.error",
        '.company-alert.warning[role="alert"]', ".company-validation-summary",
        ".payroll-message-success", ".payroll-message-error", ".alert-success", ".alert-danger",
        ".payslip-alert", ".ad-alert-success", ".ad-alert-error", ".ot-alert-success", ".ot-alert-danger",
        ".status-message.success", ".status-message.error", ".alert-box.error-box"
    ].join(",");
    const process = (root = document.querySelector(".dashboard-page-content")) => {
        if (!root) return;
        root.querySelectorAll(selectors).forEach(source => {
            if (source.hasAttribute("data-toast-persistent") || source.dataset.hrmsToastProcessed) return;
            if (source.classList.contains("validation-summary-valid")) return;
            const items = [...source.querySelectorAll("li")].map(item => item.textContent.trim()).filter(Boolean);
            const copy = source.querySelector("p, .ad-alert-content");
            const message = source.dataset.message || (items.length ? [...new Set(items)].join("\n") : (copy || source).textContent.trim());
            if (!message) return;
            const isError = source.matches(".error, .alert-danger, .company-validation-summary, .payroll-message-error, .payslip-alert-error, .ad-alert-error, .ot-alert-danger, .error-box");
            const isSuccess = source.matches(".success, .alert-success, .payroll-message-success, .payslip-alert-success, .ad-alert-success, .ot-alert-success");
            const type = source.dataset.toast || (isError ? "error" : isSuccess ? "success" : source.classList.contains("warning") ? "warning" : "info");
            // Preserve validation text for the workflow/error checks and inline field errors.
            source.dataset.hrmsToastProcessed = "true";
            show({ message, type });
        });
    };
    function copyFeedback(button, copied, message) {
        if (!button.isConnected) return;
        const dialog = button.closest("dialog");
        if (dialog && !dialog.open) return;
        let target = region;
        if (dialog) {
            target = dialogRegions.get(dialog);
            if (!target) {
                target = createRegion(dialog);
                dialogRegions.set(dialog, target);
            }
        }
        clearTimeout(copyTimers.get(button));
        button.toggleAttribute("data-copied", copied);
        if (copied) {
            copyTimers.set(button, setTimeout(() => {
                button.removeAttribute("data-copied");
                copyTimers.delete(button);
            }, 1400));
        }
        show({ message, type: copied ? "success" : "error", target });
    }

    async function copyText(button, text, { success, error }) {
        try {
            await navigator.clipboard.writeText(text);
        } catch {
            copyFeedback(button, false, error);
            return;
        }
        copyFeedback(button, true, success);
    }

    window.hrmsToast = { show, process, copyFeedback, copyText };
    // Hide action banners before the replacement page is measured/restored.
    process();
    document.addEventListener("DOMContentLoaded", () => process());
    document.addEventListener("hrms:page-ready", () => process());
})();
