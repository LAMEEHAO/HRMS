(() => {
    const form = document.querySelector(".employee-edit-form:not([data-edit-ready])");
    if (!form) return;
    form.dataset.editReady = "true";
    const editor = form.closest(".employee-edit");
    const nav = editor.querySelector("[data-edit-nav]");
    const tabs = [...nav.querySelectorAll("a")];
    const sections = tabs.map(tab => document.querySelector(tab.hash));
    const fields = [...form.querySelectorAll("[data-edit-field]")].map(wrapper => ({
        wrapper, input: wrapper.querySelector("input, select")
    }));
    fields.forEach(field => { field.initial = field.input.dataset.editOriginal ?? field.input.value; });

    const status = form.querySelector("[data-edit-status]");
    const dates = [...form.querySelectorAll("[data-edit-date]")];
    const dirtyNote = form.querySelector("[data-edit-dirty]");
    const errors = form.querySelector("[data-edit-errors]");
    const save = form.querySelector("[data-edit-save]");
    const discard = editor.querySelector("[data-edit-discard]");
    let dirty = false;
    let submitting = false;
    let pendingLink = null;

    function showDates() {
        const code = status.selectedOptions[0]?.dataset.statusCode;
        dates.forEach(date => {
            const input = date.querySelector("input");
            // Inactive date values remain in the form for the existing save handler.
            const visible = date.dataset.editDate === code || input.classList.contains("input-validation-error");
            date.classList.toggle("is-collapsed", !visible);
            date.inert = !visible;
        });
    }

    function syncDirty() {
        dirty = false;
        fields.forEach(({ wrapper, input, initial }) => {
            const changed = input.matches("[data-uppercase]") ? input.value.toUpperCase() !== initial.toUpperCase() : input.value !== initial;
            wrapper.classList.toggle("is-edited", changed);
            dirty ||= changed;
        });
        dirtyNote.hidden = !dirty;
        save.disabled = !dirty || submitting;
    }

    function reportErrors(focus) {
        const invalid = fields.map(field => field.input).filter(input =>
            !input.closest("[inert]") && (input.matches(".input-validation-error, [aria-invalid='true'], :invalid")
                || input.closest("[data-edit-field]").querySelector(".field-validation-error")?.textContent.trim()));
        errors.hidden = invalid.length === 0;
        errors.textContent = invalid.length === 1 ? form.dataset.editErrorOne
            : form.dataset.editErrorMany.replace("{count}", invalid.length);
        if (focus && invalid.length) {
            invalid[0].focus({ preventScroll: true });
            invalid[0].scrollIntoView({ block: "center" });
        }
    }

    form.addEventListener("input", () => { syncDirty(); if (!errors.hidden) queueMicrotask(() => reportErrors(false)); });
    form.addEventListener("change", () => { showDates(); syncDirty(); });
    let invalidQueued = false;
    const reportInvalid = () => {
        if (invalidQueued) return;
        invalidQueued = true;
        queueMicrotask(() => { invalidQueued = false; reportErrors(true); });
    };
    form.addEventListener("invalid", reportInvalid, true);
    form.addEventListener("submit", event => {
        if (event.defaultPrevented || submitting || !dirty) {
            if (!dirty || submitting) event.preventDefault();
            if (event.defaultPrevented && dirty && !submitting) reportInvalid();
            return;
        }
        submitting = true;
        save.disabled = true;
        save.setAttribute("aria-busy", "true");
        save.querySelector("[data-edit-save-label]").hidden = true;
        save.querySelector("[data-edit-saving]").hidden = false;
    });
    form.addEventListener("hrms:employee-edit-save-settled", () => {
        submitting = false;
        save.removeAttribute("aria-busy");
        save.querySelector("[data-edit-save-label]").hidden = false;
        save.querySelector("[data-edit-saving]").hidden = true;
        syncDirty();
    });

    function confirmDiscard(link) {
        pendingLink = link;
        if (!discard.open) discard.showModal();
    }
    form.addEventListener("employee-popup-close-request", event => {
        if (!dirty || submitting) return;
        event.preventDefault();
        confirmDiscard(null);
    });
    editor.addEventListener("click", event => {
        const link = event.target.closest("[data-edit-leave], [data-employee-popup-close]");
        if (!link || !dirty || submitting || event.button || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
        if (link.matches("[data-employee-popup-close]") && window.parent !== window) return;
        event.preventDefault();
        confirmDiscard(link);
    });
    discard.querySelector("[data-edit-keep]").addEventListener("click", () => discard.close());
    discard.querySelector("[data-edit-confirm]").addEventListener("click", () => {
        discard.close();
        dirty = false;
        if (pendingLink) {
            const destination = pendingLink.target === "_top" ? window.top : window;
            destination.location.assign(pendingLink.href);
        } else document.dispatchEvent(new Event("employee-popup-discard"));
    });

    const pagination = form.querySelector("[data-history-pagination]");
    if (pagination) {
        const pageList = form.querySelector("[data-history-pages]");
        const pages = [...pageList.querySelectorAll("[data-history-page]")];
        const buttons = [...pagination.querySelectorAll("[data-history-go]")];
        const previous = pagination.querySelector("[data-history-prev]");
        const next = pagination.querySelector("[data-history-next]");
        const range = pagination.querySelector("[data-history-range-display]");
        const pageLabel = pagination.querySelector("[data-history-label-display]");
        const reducedMotion = matchMedia("(prefers-reduced-motion: reduce)");
        let current = 0;
        let paging = false;

        function renderPage(index) {
            current = index;
            const last = pages.length - 1;
            const neighborStart = Math.max(1, Math.min(index - 1, last - 3));
            pages.forEach((page, i) => {
                page.toggleAttribute("data-history-current", i === index);
                page.inert = i !== index;
            });
            range.textContent = pages[index].dataset.historyRange;
            pageLabel.textContent = pages[index].dataset.historyLabel;
            previous.disabled = index === 0;
            next.disabled = index === last;
            let lastVisible = -1;
            buttons.forEach((button, i) => {
                const visible = pages.length <= 5 || i === 0 || i === last || (i >= neighborStart && i <= neighborStart + 2);
                button.hidden = !visible;
                button.previousElementSibling.hidden = !visible || i <= lastVisible + 1;
                if (visible) lastVisible = i;
                if (i === index) button.setAttribute("aria-current", "page");
                else button.removeAttribute("aria-current");
            });
        }

        pageList.dataset.historyPaginated = "";
        renderPage(0);
        pagination.hidden = false;

        pagination.addEventListener("click", async event => {
            const button = event.target.closest("button");
            if (!button || paging) return;
            const index = button === previous ? current - 1 : button === next ? current + 1 : Number(button.dataset.historyGo) - 1;
            if (index < 0 || index >= pages.length || index === current) return;
            paging = true;
            const fade = !reducedMotion.matches;
            if (fade) await pages[current].animate({ opacity: [1, 0] }, 75).finished;
            const restoreFocus = document.activeElement === button;
            renderPage(index);
            if (restoreFocus && button.disabled) {
                const pageButton = buttons[index];
                const focusTarget = pageButton.getClientRects().length ? pageButton : (next.disabled ? previous : next);
                focusTarget.focus({ preventScroll: true });
            }
            if (fade) await pages[index].animate({ opacity: [0, 1] }, 75).finished;
            paging = false;
        });
    }

    const markTab = index => tabs.forEach((tab, i) => {
        if (i === index) tab.setAttribute("aria-current", "location");
        else tab.removeAttribute("aria-current");
    });
    let scrollFrame = 0;
    function syncTab() {
        if (scrollFrame || !form.isConnected) return;
        scrollFrame = requestAnimationFrame(() => {
            scrollFrame = 0;
            const edge = nav.getBoundingClientRect().bottom + 28;
            const current = sections.findLastIndex(section => section.getBoundingClientRect().top <= edge);
            const atBottom = Math.ceil(window.scrollY + window.innerHeight) >= document.documentElement.scrollHeight - 2;
            markTab(atBottom && window.scrollY > 0 ? sections.length - 1 : Math.max(current, 0));
        });
    }
    tabs.forEach((tab, index) => tab.addEventListener("click", event => {
        if (event.button || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
        event.preventDefault();
        markTab(index);
        sections[index].scrollIntoView({ block: "start", behavior: matchMedia("(prefers-reduced-motion: reduce)").matches ? "auto" : "smooth" });
    }));
    const lifetime = new AbortController();
    window.addEventListener("scroll", syncTab, { passive: true, signal: lifetime.signal });
    document.addEventListener("hrms:page-ready", () => {
        if (!form.isConnected) lifetime.abort();
    }, { signal: lifetime.signal });
    showDates();
    syncDirty();
    reportErrors(true);
})();
