(() => {
    const root = document.documentElement;
    const dialog = document.querySelector("[data-appearance-dialog]");
    const trigger = document.querySelector("[data-appearance-open]");
    const accountMenu = trigger?.closest(".sidebar-profile-menu");
    const personalForm = dialog?.querySelector("[data-appearance-form]");
    const t = (key) => window.t?.(key) ?? key;
    const modeLabel = (mode) => t({ light: "Light", dark: "Dark", system: "Follow system" }[mode]);
    let personalChoice = personalForm?.elements.appearanceMode.value;

    trigger?.addEventListener("click", () => {
        personalForm.elements.appearanceMode.value = personalChoice;
        personalForm.querySelector("[data-appearance-error]").hidden = true;
        accountMenu.open = false;
        if (!dialog.open) dialog.showModal();
        personalForm.querySelector(":checked")?.focus();
    });
    dialog?.querySelectorAll("[data-appearance-close]").forEach(button => {
        button.addEventListener("click", () => dialog.close());
    });
    dialog?.addEventListener("cancel", event => {
        if (personalForm.hasAttribute("aria-busy")) event.preventDefault();
    });
    dialog?.addEventListener("close", () => {
        // The account menu is closed, so its summary is the visible return target.
        accountMenu.querySelector("summary")?.focus({ preventScroll: true });
    });

    async function save(event, form) {
        event.preventDefault();
        if (form.hasAttribute("aria-busy")) return;
        const error = form.querySelector("[data-appearance-error]");
        const controls = [...form.querySelectorAll("button, select, input[type=radio]")].filter(control => !control.disabled);
        const fields = new FormData(form);
        error.hidden = true;
        form.setAttribute("aria-busy", "true");
        controls.forEach(control => { control.disabled = true; });

        try {
            const response = await fetch(form.action, {
                method: "POST",
                credentials: "same-origin",
                headers: { Accept: "application/json" },
                body: fields
            });
            const state = await response.json().catch(() => null);
            if (!response.ok || !["light", "dark", "system"].includes(state?.mode)) {
                error.textContent = state?.message || t("Appearance could not be saved. Try again.");
                error.hidden = false;
                return;
            }
            root.dataset.appearance = state.mode;
            if (personalForm) {
                personalChoice = state.hasPersonalChoice ? state.mode : "company";
                personalForm.querySelector("[data-appearance-default-label]").textContent = modeLabel(state.companyDefault);
                trigger.querySelector("[data-appearance-mode-label]").textContent = modeLabel(state.mode);
            }
            if (form === personalForm) dialog.close();
            window.hrmsToast?.show({
                type: "success",
                message: t(form === personalForm ? "Appearance updated." : "Company default appearance updated.")
            });
        } catch {
            error.textContent = t("Appearance could not be saved. Try again.");
            error.hidden = false;
        } finally {
            form.removeAttribute("aria-busy");
            controls.forEach(control => { control.disabled = false; });
            if (!error.hidden || form !== personalForm) event.submitter?.focus({ preventScroll: true });
        }
    }

    document.addEventListener("submit", event => {
        const form = event.target;
        if (form.matches("[data-appearance-form], [data-company-appearance-form]")) save(event, form);
    });
})();

(() => {
    const menu = document.querySelector("[data-company-palette-menu]");
    if (!menu) return;
    const form = menu.querySelector("[data-company-palette-form]");
    const summary = menu.querySelector("summary");
    const status = form.querySelector("[data-company-palette-status]");
    const color = form.elements.customColor;
    const preview = form.querySelector("[data-theme-custom-preview]");
    const swatches = [...form.querySelectorAll("[data-palette-color]")];
    const options = [...form.querySelectorAll("[data-theme-option]")];
    const currentSwatch = menu.querySelector("[data-current-palette]");

    function previewCustom(value) {
        color.value = value;
        preview.style.setProperty("--preview-color", value);
        for (const swatch of swatches) {
            const selected = swatch.dataset.paletteColor === value;
            swatch.classList.toggle("selected", selected);
            swatch.setAttribute("aria-pressed", String(selected));
        }
    }

    color.addEventListener("input", () => previewCustom(color.value));
    for (const swatch of swatches)
        swatch.addEventListener("click", () => previewCustom(swatch.dataset.paletteColor));

    const root = document.documentElement;
    const t = key => window.t?.(key) ?? key;
    let savedPalette = { theme: root.dataset.theme, customColor: root.style.getPropertyValue("--custom-accent").trim() || color.value };
    let transitionTimer;

    function displayPalette({ theme, customColor }) {
        root.classList.add("is-switching-palette");
        clearTimeout(transitionTimer);
        transitionTimer = setTimeout(() => root.classList.remove("is-switching-palette"), 230);
        root.dataset.theme = theme;
        root.style.setProperty("--custom-accent", customColor);
        root.style.setProperty("--custom-accent-rgb", customColor.slice(1).match(/../g).map(value => parseInt(value, 16)).join(", "));
        currentSwatch.className = "theme-current-swatch theme-swatch-" + theme;
        currentSwatch.style.backgroundColor = theme === "custom" ? customColor : "";
        for (const option of options) {
            const selected = option.value === theme;
            option.classList.toggle("selected", selected);
            option.setAttribute("aria-pressed", String(selected));
        }
    }

    form.addEventListener("submit", async event => {
        event.preventDefault();
        const button = event.submitter;
        if (!button || form.hasAttribute("aria-busy")) return;
        const fields = new FormData(form, button);
        const selection = { theme: button.value, customColor: color.value };
        const errorMessage = t("Unable to save the theme. Please try again.");
        form.setAttribute("aria-busy", "true");
        status.classList.remove("is-error");
        status.textContent = t("Applying theme…");
        displayPalette(selection);

        try {
            const response = await fetch(form.action, {
                method: "POST",
                body: fields,
                headers: { Accept: "application/json" },
                credentials: "same-origin"
            });
            const result = await response.json().catch(() => null);
            if (!response.ok || !result?.theme) throw new Error(result?.message ?? errorMessage);
            savedPalette = { theme: result.theme, customColor: result.customColor };
            if (savedPalette.theme !== selection.theme || savedPalette.customColor !== selection.customColor)
                displayPalette(savedPalette);
            status.textContent = result.message;
        } catch (error) {
            displayPalette(savedPalette);
            status.classList.add("is-error");
            status.textContent = error instanceof Error && error.name === "Error" ? error.message : errorMessage;
        } finally {
            form.removeAttribute("aria-busy");
        }
    });
    document.addEventListener("click", event => {
        if (menu.open && !menu.contains(event.target)) menu.open = false;
    });
    menu.addEventListener("keydown", event => {
        if (menu.open && event.key === "Escape") {
            menu.open = false;
            summary.focus();
        }
    });
    document.addEventListener("hrms:before-navigate", () => { menu.open = false; });
})();
