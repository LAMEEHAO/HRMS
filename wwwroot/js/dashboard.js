(() => {
    const shell = document.querySelector("[data-dashboard-shell]");
    if (!shell) return;

    const collapseButton = shell.querySelector("[data-sidebar-collapse]");
    const openButton = shell.querySelector("[data-sidebar-open]");
    const closeButtons = shell.querySelectorAll("[data-sidebar-close], [data-sidebar-backdrop]");
    const search = shell.querySelector("[data-dashboard-search]");
    const storageKey = "hq-hrms-sidebar-collapsed";

    const setCollapsed = (collapsed) => {
        shell.classList.toggle("sidebar-collapsed", collapsed);
        collapseButton?.setAttribute("aria-expanded", (!collapsed).toString());
        try { window.localStorage.setItem(storageKey, collapsed ? "true" : "false"); } catch { }
    };

    try {
        if (window.localStorage.getItem(storageKey) === "true" && window.innerWidth > 920) {
            setCollapsed(true);
        }
    } catch { }

    collapseButton?.addEventListener("click", () => {
        setCollapsed(!shell.classList.contains("sidebar-collapsed"));
    });

    shell.querySelectorAll(".nav-group-summary").forEach((summary) => {
        summary.addEventListener("click", (event) => {
            if (!shell.classList.contains("sidebar-collapsed") || window.innerWidth <= 920) return;

            // In icon-only mode, a group icon is a shortcut to that group's
            // first available page. Expanding first also persists the full
            // sidebar state while the destination page is loading.
            event.preventDefault();
            setCollapsed(false);
            const group = summary.closest(".nav-group");
            if (!group) return;

            shell.querySelectorAll(".nav-group[open]").forEach((openGroup) => {
                if (openGroup !== group) openGroup.removeAttribute("open");
            });
            group.open = true;

            const firstPage = group.querySelector(".nav-submenu a[href]");
            if (firstPage) window.location.assign(firstPage.href);
        });
    });

    shell.querySelector(".sidebar-dashboard-link")?.addEventListener("click", () => {
        if (shell.classList.contains("sidebar-collapsed") && window.innerWidth > 920) {
            setCollapsed(false);
        }
    });

    const setMobileOpen = (open) => {
        shell.classList.toggle("mobile-sidebar-open", open);
        document.body.style.overflow = open ? "hidden" : "";
    };

    openButton?.addEventListener("click", () => setMobileOpen(true));
    closeButtons.forEach((button) => button.addEventListener("click", () => setMobileOpen(false)));
    shell.querySelectorAll(".nav-submenu a, .sidebar-dashboard-link").forEach((link) => {
        link.addEventListener("click", () => setMobileOpen(false));
    });

    const normalize = (value) => value.toLocaleLowerCase().trim();
    const filterNavigation = (query) => {
        shell.querySelectorAll(".nav-group").forEach((group) => {
            const links = [...group.querySelectorAll("[data-nav-search]")];
            let matches = false;
            links.forEach((link) => {
                const match = !query || normalize(link.dataset.navSearch || "").includes(query);
                link.hidden = !match;
                matches ||= match;
            });
            group.hidden = !matches;
            if (query && matches) group.open = true;
        });

        shell.querySelectorAll("[data-module-card]").forEach((card) => {
            const matches = !query || normalize(card.dataset.searchText || "").includes(query);
            card.classList.toggle("is-filtered-out", !matches);
        });
    };

    search?.addEventListener("input", () => filterNavigation(normalize(search.value)));

    const themeMenu = shell.querySelector("[data-theme-menu]");
    const themeForm = shell.querySelector("[data-theme-form]");
    const themeStatus = shell.querySelector("[data-theme-status]");

    themeForm?.addEventListener("submit", async (event) => {
        event.preventDefault();
        const selectedButton = event.submitter?.closest("[data-theme-option]");
        const selectedTheme = selectedButton?.value;
        if (!selectedButton || !selectedTheme) return;

        const options = [...themeForm.querySelectorAll("[data-theme-option]")];
        options.forEach((option) => { option.disabled = true; });
        if (themeStatus) {
            themeStatus.classList.remove("is-error");
            themeStatus.textContent = "Applying theme…";
        }

        try {
            const formData = new FormData(themeForm);
            formData.set("theme", selectedTheme);
            const response = await fetch(themeForm.action, {
                method: "POST",
                body: formData,
                credentials: "same-origin",
                headers: { "Accept": "application/json" }
            });
            if (!response.ok) throw new Error("Theme update failed");

            const result = await response.json();
            document.documentElement.dataset.theme = result.theme;
            options.forEach((option) => {
                const active = option.value === result.theme;
                option.classList.toggle("selected", active);
                option.setAttribute("aria-pressed", active.toString());
            });

            const currentSwatch = themeMenu?.querySelector(".theme-current-swatch");
            if (currentSwatch) {
                currentSwatch.className = `theme-current-swatch theme-swatch-${result.theme}`;
            }

            if (themeStatus) themeStatus.textContent = "Theme applied across HQ HRMS.";
            window.setTimeout(() => themeMenu?.removeAttribute("open"), 700);
        } catch {
            if (themeStatus) {
                themeStatus.classList.add("is-error");
                themeStatus.textContent = "Unable to save the theme. Please try again.";
            }
        } finally {
            options.forEach((option) => { option.disabled = false; });
        }
    });

    document.addEventListener("keydown", (event) => {
        if ((event.metaKey || event.ctrlKey) && event.key.toLocaleLowerCase() === "k") {
            event.preventDefault();
            search?.focus();
        }
        if (event.key === "Escape") {
            setMobileOpen(false);
            if (search && search.value) {
                search.value = "";
                filterNavigation("");
            }
        }
    });

    document.addEventListener("click", (event) => {
        document.querySelectorAll(".profile-menu[open], .theme-menu[open]").forEach((menu) => {
            if (!menu.contains(event.target)) menu.removeAttribute("open");
        });
    });

    window.addEventListener("resize", () => {
        if (window.innerWidth > 920) setMobileOpen(false);
    });
})();
