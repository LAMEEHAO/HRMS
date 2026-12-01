(() => {
    const shell = document.querySelector("[data-dashboard-shell]");
    if (!shell) return;

    // Give mouse and keyboard users the same temporary highlight on interactive cards.
    const pressCardSelector = "button[data-dashboard-press-card]";
    shell.addEventListener("pointerdown", event => {
        const card = document.activeElement;
        if (card?.matches(pressCardSelector) && !card.contains(event.target)) card.blur();
    }, true);
    shell.addEventListener("click", event => {
        if (!event.detail) return;
        const card = event.target.closest(pressCardSelector);
        if (card && !card.disabled && document.activeElement !== card) card.focus({ preventScroll: true });
    }, true);

    const collapseButton = shell.querySelector("[data-sidebar-collapse]");
    const openButton = shell.querySelector("[data-sidebar-open]");
    const closeButtons = shell.querySelectorAll("[data-sidebar-close], [data-sidebar-backdrop]");
    const search = shell.querySelector("[data-dashboard-search]");
    const storageKey = "hq-hrms-sidebar-collapsed";

    let collapseTimer;
    const setCollapsed = (collapsed, animate = false) => {
        clearTimeout(collapseTimer);
        shell.classList.remove("sb-precollapse");
        collapseButton?.setAttribute("aria-expanded", (!collapsed).toString());
        if (animate && collapsed && window.innerWidth > 920 && !window.matchMedia("(prefers-reduced-motion: reduce)").matches) {
            shell.classList.add("sb-precollapse");
            collapseTimer = setTimeout(() => setCollapsed(true), 120);
            return;
        }
        shell.querySelector(".sidebar-profile-menu")?.removeAttribute("open");
        shell.classList.toggle("sidebar-collapsed", collapsed);
        collapseButton?.setAttribute("aria-expanded", (!collapsed).toString());
        const label = collapsed ? t('Expand sidebar') : t('Collapse sidebar');
        collapseButton?.setAttribute("aria-label", label);
        collapseButton?.setAttribute("title", label);
        try { window.localStorage.setItem(storageKey, collapsed ? "true" : "false"); } catch { }
    };

    try {
        if (window.localStorage.getItem(storageKey) === "true" && window.innerWidth > 920) {
            setCollapsed(true);
        }
    } catch { }

    collapseButton?.addEventListener("click", () => {
        setCollapsed(collapseButton.getAttribute("aria-expanded") !== "false", true);
    });

    const setMobileOpen = (open) => {
        if (!open) shell.querySelector(".sidebar-profile-menu")?.removeAttribute("open");
        shell.classList.toggle("mobile-sidebar-open", open);
        document.body.style.overflow = open ? "hidden" : "";
    };

    openButton?.addEventListener("click", () => setMobileOpen(true));
    closeButtons.forEach((button) => button.addEventListener("click", () => setMobileOpen(false)));
    shell.querySelectorAll(".nav-submenu a, .sidebar-dashboard-link").forEach((link) => {
        link.addEventListener("click", () => setMobileOpen(false));
    });

    // ---- keep the menu where it was ----
    // A sidebar click that stays under /Dashboard swaps only the page content, so
    // the menu is never rebuilt and stays put. Leave and Payroll modules are not
    // under /Dashboard: the module URL redirects to /Leave/... or /Payroll/..., and
    // navigateDashboard opens those with a full page load. The server then renders
    // the menu again - scrolled to the top, with only the active group open - and
    // the item that was just clicked can be out of sight. The scroll position and
    // the open groups are kept per tab in sessionStorage and put back on load; a
    // new tab starts fresh and just reveals the current page.
    const navScroller = shell.querySelector("[data-sidebar-navigation]");
    const navScrollKey = "hq-hrms-sidebar-scroll";
    const navGroupsKey = "hq-hrms-sidebar-groups-v2:" + (shell.dataset.navigationUser || "anonymous");
    const readTabState = (key) => { try { return window.sessionStorage.getItem(key); } catch { return null; } };
    const writeTabState = (key, value) => { try { window.sessionStorage.setItem(key, value); } catch { } };
    const navGroupName = (group) =>
        group.dataset.navGroupCode || group.querySelector(":scope > .nav-group-summary .nav-label")?.textContent.trim() || "";

    const saveNavGroups = () => {
        // Searching opens every matching group. That is a view of the results,
        // not a choice about the menu, so it is not remembered.
        if (search?.value.trim()) return;
        const open = [...shell.querySelectorAll(".nav-group")].filter(group =>
            group.querySelector(".sb-submenu-motion") ? group.classList.contains("sb-expanded") : group.open
        ).map(navGroupName).filter(Boolean);
        try { window.localStorage.setItem(navGroupsKey, JSON.stringify(open)); } catch { }
    };

    const saveNavScroll = () => {
        if (navScroller) writeTabState(navScrollKey, String(Math.round(navScroller.scrollTop)));
    };

    // Brings the current page's menu item into view, and does nothing when it is
    // already visible - the usual case, because it was just clicked.
    const revealActiveNavLink = () => {
        const active = navScroller?.querySelector("a.active");
        if (!active) return;
        const link = active.getBoundingClientRect();
        if (link.height === 0) return; // not rendered: icon-only sidebar, filtered out
        const box = navScroller.getBoundingClientRect();
        const margin = 12;
        if (link.bottom > box.bottom - margin) navScroller.scrollTop += link.bottom - box.bottom + margin;
        else if (link.top < box.top + margin) navScroller.scrollTop -= box.top - link.top + margin;
    };

    // Groups first: the saved offset was measured with them open. Groups are only
    // ever opened here, never closed, so the server's active group stays open.
    try {
        const savedValue = window.localStorage.getItem(navGroupsKey);
        const savedGroups = savedValue ? JSON.parse(savedValue) : null;
        if (Array.isArray(savedGroups)) {
            shell.querySelectorAll(".nav-group").forEach((group) => {
                group.open = !!group.querySelector("a.active") || savedGroups.includes(navGroupName(group));
            });
        }
    } catch { }
    const savedNavScroll = Number.parseInt(readTabState(navScrollKey) ?? "", 10);
    if (navScroller && Number.isFinite(savedNavScroll) && savedNavScroll > 0) navScroller.scrollTop = savedNavScroll;
    revealActiveNavLink();

    // Listeners go on after the restore above: a <details> that is open in the
    // server's markup fires "toggle" once on load, and hearing that first would
    // overwrite the saved groups with the server's one.
    shell.addEventListener("toggle", (event) => {
        if (event.target instanceof HTMLElement && event.target.matches(".nav-group")) saveNavGroups();
    }, true);
    let navScrollSaveQueued = false;
    navScroller?.addEventListener("scroll", () => {
        if (navScrollSaveQueued) return;
        navScrollSaveQueued = true;
        window.requestAnimationFrame(() => { navScrollSaveQueued = false; saveNavScroll(); });
    }, { passive: true });
    window.addEventListener("pagehide", saveNavScroll);

    const accordionWorkspace = '[data-nav-group-code="MY_SPACE"], [data-nav-group-code="MY_TEAM"]';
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
            if (group.matches(accordionWorkspace)) {
                group.dispatchEvent(new CustomEvent("my-space:filter", { detail: { query } }));
            }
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
    const themeColorInput = themeForm?.querySelector("[data-theme-color]");
    const themeCustomPreview = themeForm?.querySelector("[data-theme-custom-preview]");
    const paletteColors = [...(themeForm?.querySelectorAll("[data-palette-color]") || [])];

    const normalizeHex = (value) => /^#[0-9a-f]{6}$/i.test(value || "") ? value.toLowerCase() : "#4358ed";
    const hexToRgb = (value) => {
        const color = normalizeHex(value);
        return [color.slice(1, 3), color.slice(3, 5), color.slice(5, 7)]
            .map((part) => Number.parseInt(part, 16))
            .join(", ");
    };
    const updateCustomPreview = (value) => {
        const color = normalizeHex(value);
        if (themeColorInput) themeColorInput.value = color;
        themeCustomPreview?.style.setProperty("--preview-color", color);
        paletteColors.forEach((option) => {
            const selected = option.dataset.paletteColor?.toLowerCase() === color;
            option.classList.toggle("selected", selected);
            option.setAttribute("aria-pressed", selected.toString());
        });
    };

    paletteColors.forEach((option) => {
        option.addEventListener("click", () => updateCustomPreview(option.dataset.paletteColor));
    });
    themeColorInput?.addEventListener("input", () => updateCustomPreview(themeColorInput.value));

    themeForm?.addEventListener("submit", async (event) => {
        event.preventDefault();
        const selectedButton = event.submitter?.closest("[data-theme-option]");
        const selectedTheme = selectedButton?.value;
        if (!selectedButton || !selectedTheme) return;

        const options = [...themeForm.querySelectorAll("[data-theme-option]")];
        options.forEach((option) => { option.disabled = true; });
        if (themeStatus) {
            themeStatus.classList.remove("is-error");
            themeStatus.textContent = t('Applying theme…');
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
            if (result.theme === "custom") {
                const customColor = normalizeHex(result.customColor);
                document.documentElement.style.setProperty("--custom-accent", customColor);
                document.documentElement.style.setProperty("--custom-accent-rgb", hexToRgb(customColor));
                updateCustomPreview(customColor);
            }
            options.forEach((option) => {
                const active = option.value === result.theme;
                option.classList.toggle("selected", active);
                option.setAttribute("aria-pressed", active.toString());
            });

            const currentSwatch = themeMenu?.querySelector(".theme-current-swatch");
            if (currentSwatch) {
                currentSwatch.className = `theme-current-swatch theme-swatch-${result.theme}`;
                currentSwatch.style.background = result.theme === "custom"
                    ? normalizeHex(result.customColor)
                    : "";
            }

            if (themeStatus) {
                themeStatus.textContent = window.hrmsToast ? "" : t('Theme applied across HRMS.');
            }
            window.hrmsToast?.show({ type: "success", message: t('Theme applied across HRMS.') });
            window.setTimeout(() => themeMenu?.removeAttribute("open"), 700);
        } catch {
            if (themeStatus) {
                themeStatus.classList.add("is-error");
                themeStatus.textContent = window.hrmsToast ? "" : t('Unable to save the theme. Please try again.');
            }
            window.hrmsToast?.show({ type: "error", message: t('Unable to save the theme. Please try again.') });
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
            document.querySelectorAll(".profile-menu[open], .theme-menu[open]").forEach((menu) => {
                menu.removeAttribute("open");
            });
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

    // Smooth dashboard navigation -------------------------------------------------
    // GET navigation stays inside the existing dashboard shell. The server still
    // renders every destination normally, so direct links, refresh, authentication,
    // authorization and browsers without fetch keep their original behaviour.
    const dashboardMain = shell.querySelector(".dashboard-main");
    const pageContent = shell.querySelector(".dashboard-page-content");
    const reduceMotion = window.matchMedia("(prefers-reduced-motion: reduce)");
    let navigationController = null;
    let renderedNavigationUrl = window.location.href;
    let navigationSequence = 0;
    let pendingNavigationUrl = null;
    let scrollStateQueued = false;
    let navigationNotice = null;

    const clearNavigationNotice = () => {
        navigationNotice?.dismiss?.();
        navigationNotice?.remove?.();
        navigationNotice = null;
    };

    const showNavigationNotice = (message, retry, options = {}) => {
        clearNavigationNotice();
        const { title: noticeTitle = t('Connection interrupted'), type = "error", actionLabel = t('Try again') } = options;
        if (window.hrmsToast) {
            navigationNotice = window.hrmsToast.show({
                type, title: noticeTitle, message, action: retry, actionLabel
            });
            return;
        }
        const notice = document.createElement("div");
        notice.className = "dashboard-navigation-notice";
        notice.dataset.noticeType = type;
        notice.setAttribute("role", type === "error" ? "alert" : "status");
        notice.setAttribute("aria-live", type === "error" ? "assertive" : "polite");

        const icon = document.createElement("span");
        icon.className = "dashboard-navigation-notice-icon";
        icon.setAttribute("aria-hidden", "true");
        icon.textContent = "!";

        const copy = document.createElement("div");
        const title = document.createElement("strong");
        title.textContent = noticeTitle;
        const detail = document.createElement("small");
        detail.textContent = message;
        copy.append(title, detail);

        const actions = document.createElement("div");
        if (retry) {
            const retryButton = document.createElement("button");
            retryButton.type = "button";
            retryButton.textContent = actionLabel;
            retryButton.addEventListener("click", () => {
                clearNavigationNotice();
                retry();
            }, { once: true });
            actions.appendChild(retryButton);
        }

        const closeButton = document.createElement("button");
        closeButton.type = "button";
        closeButton.className = "dashboard-navigation-notice-close";
        closeButton.setAttribute("aria-label", t('Dismiss navigation message'));
        closeButton.textContent = "×";
        closeButton.addEventListener("click", clearNavigationNotice, { once: true });
        actions.appendChild(closeButton);

        notice.append(icon, copy, actions);
        dashboardMain?.appendChild(notice);
        navigationNotice = notice;
        window.requestAnimationFrame(() => notice.classList.add("visible"));
    };

    const isDashboardUrl = (url) => {
        if (url.origin !== window.location.origin) return false;
        const path = url.pathname.toLocaleLowerCase();
        if (path.startsWith("/dashboard")) return true;
        if (!path.startsWith("/learning")) return false;
        if (path.startsWith("/learning/quiz")
            || path.startsWith("/learning/certificate")
            || path.startsWith("/learning/courseedit")
            || path.startsWith("/learning/sharedcourseedit")) {
            return false;
        }
        const handler = url.searchParams?.get("handler");
        if (handler && handler.toLocaleLowerCase().startsWith("export")) return false;
        return true;
    };

    const captureScrollState = () => {
        const elements = {};
        document.querySelectorAll("[data-smooth-scroll-key]").forEach((element) => {
            const key = element.dataset.smoothScrollKey;
            if (!key) return;
            elements[key] = { top: element.scrollTop, left: element.scrollLeft };
        });
        return {
            x: dashboardMain?.scrollLeft ?? window.scrollX,
            y: dashboardMain?.scrollTop ?? window.scrollY,
            elements
        };
    };

    const rememberCurrentScroll = () => {
        const state = { ...(window.history.state || {}), hrmsDashboard: true, scroll: captureScrollState() };
        window.history.replaceState(state, "", window.location.href);
    };

    const queueScrollState = () => {
        if (scrollStateQueued) return;
        scrollStateQueued = true;
        window.requestAnimationFrame(() => {
            scrollStateQueued = false;
            rememberCurrentScroll();
        });
    };

    const restoreScrollState = (state, immediate = false) => {
        const scroll = state || { x: 0, y: 0, elements: {} };
        const restore = () => {
            Object.entries(scroll.elements || {}).forEach(([key, position]) => {
                const element = [...document.querySelectorAll("[data-smooth-scroll-key]")]
                    .find((candidate) => candidate.dataset.smoothScrollKey === key);
                if (element) {
                    element.scrollTop = position.top || 0;
                    element.scrollLeft = position.left || 0;
                }
            });
            if (dashboardMain) {
                dashboardMain.scrollTo({ left: scroll.x || 0, top: scroll.y || 0, behavior: "instant" });
            } else {
                window.scrollTo({ left: scroll.x || 0, top: scroll.y || 0, behavior: "instant" });
            }
        };
        if (immediate) restore();
        else window.requestAnimationFrame(restore);
    };

    // Dedicated Razor pages declare the module they represent. Their URL often
    // differs from the /module/... sidebar link after a redirect. Use that
    // identity rather than guessing from a path, scope, record ID or handler.
    const syncSidebarSelection = (url, source = pageContent) => {
        const marker = source.querySelector("[data-sidebar-current-module]");
        const module = marker?.dataset.sidebarCurrentModule?.trim().toLowerCase();
        const dashboard = marker?.dataset.sidebarIsDashboard === "true";
        const links = [...shell.querySelectorAll(".sidebar-navigation a[href]:not([data-my-space-pin-link])")];
        let activeLink = null;
        if (marker) {
            if (module) {
                activeLink = links.find(link => {
                    const path = new URL(link.href, window.location.origin).pathname.replace(/\/$/, "").toLowerCase();
                    return path.endsWith(`/module/${module}`);
                }) || links.find(link => new URL(link.href, window.location.origin).pathname.replace(/\/$/, "").toLowerCase()
                    === url.pathname.replace(/\/$/, "").toLowerCase()) || null;
            } else if (dashboard) {
                activeLink = links.find(link => new URL(link.href, window.location.origin).pathname.replace(/\/$/, "").toLowerCase()
                    === url.pathname.replace(/\/$/, "").toLowerCase()) || null;
            }
        } else {
            // Retain exact-link selection for older responses without metadata.
            activeLink = links.find(link => new URL(link.href, window.location.origin).pathname.replace(/\/$/, "").toLowerCase()
                === url.pathname.replace(/\/$/, "").toLowerCase()) || null;
        }
        links.forEach(link => {
            const active = link === activeLink;
            link.classList.toggle("active", active);
            if (active) link.setAttribute("aria-current", "page");
            else link.removeAttribute("aria-current");
        });
        const activeGroup = activeLink?.closest(".nav-group");
        shell.querySelectorAll(".nav-group-summary").forEach(summary => {
            const active = summary.closest(".nav-group") === activeGroup;
            summary.classList.toggle("active", active);
            if (active) {
                activeGroup.open = true;
                // sidebar-polish uses this class for the animated submenu;
                // <details open> alone does not reveal it after soft navigation.
                activeGroup.classList.add("sb-expanded");
                summary.setAttribute("aria-expanded", "true");
                const submenu = activeGroup.querySelector(".nav-submenu");
                if (submenu && !shell.classList.contains("sidebar-collapsed")) submenu.inert = false;
            }
        });
        shell.querySelectorAll(accordionWorkspace).forEach(group => group.dispatchEvent(new Event("my-space:route")));
        revealActiveNavLink();
    };
    syncSidebarSelection(new URL(window.location.href));

    const collectPageScripts = (nextDocument) => [...nextDocument.scripts]
        .filter((script) => {
            const type = (script.type || "").toLocaleLowerCase();
            if (type && type !== "text/javascript" && type !== "module") return false;
            if (!script.src) return script.textContent.trim().length > 0;
            const path = new URL(script.src, window.location.origin).pathname.toLocaleLowerCase();
            return !path.endsWith("/js/dashboard.js") && !path.endsWith("/js/dashboard-toasts.js");
        })
        .map((script) => ({
            src: script.src,
            text: script.textContent,
            type: script.type,
            noModule: script.noModule
        }));

    const runPageScripts = async (scripts) => {
        document.querySelectorAll("script[data-smooth-page-script]").forEach((script) => script.remove());
        for (const descriptor of scripts) {
            await new Promise((resolve, reject) => {
                const script = document.createElement("script");
                script.dataset.smoothPageScript = "";
                if (descriptor.type) script.type = descriptor.type;
                if (descriptor.noModule) script.noModule = true;
                if (descriptor.src) {
                    script.src = descriptor.src;
                    script.onload = resolve;
                    script.onerror = reject;
                } else {
                    script.textContent = descriptor.text;
                }
                document.body.appendChild(script);
                if (!descriptor.src) resolve();
            });
        }
    };

    const focusUpdatedContent = (samePath) => {
        const preferred = samePath
            ? pageContent?.querySelector(".ar-group-list a.selected, .ms-tree-row.selected a, .ug-group-card.selected a, .uag-user-list a.selected")
            : pageContent?.querySelector("h1");
        if (!preferred) return;
        const hadTabIndex = preferred.hasAttribute("tabindex");
        if (!hadTabIndex) preferred.setAttribute("tabindex", "-1");
        preferred.focus({ preventScroll: true });
        if (!hadTabIndex) preferred.addEventListener("blur", () => preferred.removeAttribute("tabindex"), { once: true });
    };

    const currentCycleIndicator = () => pageContent.querySelector(
        '.appraisal-cycle-switch [aria-current="page"] .appraisal-cycle-indicator');
    const cycleIndicatorAnimations = new WeakMap();

    const cycleBounds = (element) => {
        const rect = element.getBoundingClientRect();
        const nav = element.closest('.appraisal-cycle-switch').getBoundingClientRect();
        return { x: rect.left - nav.left, y: rect.top - nav.top, width: rect.width, height: rect.height };
    };

    function slideCycleIndicator(indicator, from, destination) {
        cycleIndicatorAnimations.get(indicator)?.cancel();
        if (reduceMotion.matches || !from || typeof indicator.animate !== "function") return;
        const home = cycleBounds(indicator);
        const to = destination ? cycleBounds(destination) : home;
        if (!home.width || !home.height || !from.width || !from.height) return;
        const transform = (rect) => `translate(${rect.x - home.x}px, ${rect.y - home.y}px) scale(${rect.width / home.width}, ${rect.height / home.height})`;
        const first = transform(from);
        const last = transform(to);
        if (first === last && !destination) return;

        const animation = indicator.animate(
            [{ transform: first }, { transform: last }],
            { duration: 210, easing: 'ease-out', fill: destination ? 'forwards' : 'none' });
        cycleIndicatorAnimations.set(indicator, animation);
    }

    async function navigateDashboard(rawUrl, options = {}) {
        if (!pageContent || !window.fetch) {
            window.location.assign(rawUrl);
            return;
        }

        const requestedUrl = new URL(rawUrl, window.location.href);
        if (!isDashboardUrl(requestedUrl)) {
            window.location.assign(requestedUrl.href);
            return;
        }

        if (navigationController && pendingNavigationUrl === requestedUrl.href) return;
        if (document.dispatchEvent(new CustomEvent("hrms:before-navigate", { cancelable: true, detail: { url: requestedUrl.href } })) === false) {
            // A canceled browser Back/Forward has already changed the address. Keep it aligned with the unsaved page.
            if (options.historyMode === "pop" && window.location.href !== renderedNavigationUrl)
                window.history.pushState({ hrmsDashboard: true, scroll: captureScrollState() }, "", renderedNavigationUrl);
            return;
        }

        const samePath = requestedUrl.pathname === window.location.pathname;
        const currentScroll = captureScrollState();
        const destinationScroll = options.restoreScroll
            || (samePath ? currentScroll : { x: 0, y: 0, elements: {} });
        const sequence = ++navigationSequence;

        navigationController?.abort();
        const controller = new AbortController();
        navigationController = controller;
        pendingNavigationUrl = requestedUrl.href;
        clearNavigationNotice();
        dashboardMain?.classList.add("is-navigating");
        pageContent.setAttribute("aria-busy", "true");

        let contentUpdated = false;
        const segment = options.cycleSegment;
        const indicator = segment?.isConnected ? currentCycleIndicator() : null;
        if (indicator && !reduceMotion.matches)
            slideCycleIndicator(indicator, cycleBounds(indicator), segment);

        try {
            const response = await window.fetch(requestedUrl.href, {
                method: "GET",
                credentials: "same-origin",
                signal: controller.signal,
                headers: {
                    Accept: "text/html",
                    "X-Requested-With": "HRMS-Smooth-Navigation"
                }
            });
            if (sequence !== navigationSequence || controller.signal.aborted) return;
            if (!response.ok) {
                const status = response.status;
                const message = status === 401
                    ? t('Your session has expired. Sign in again to open this page.')
                    : status === 403
                        ? t('Your account does not have access to this page in the current company. Ask an administrator to review your assigned permissions.')
                        : status === 404
                            ? t('This page is no longer available. Refresh your dashboard to update the menu.')
                            : status >= 500
                                ? t('The server could not open this page. Your current page is still here. Please try again later.')
                                : t('This page could not be opened. Your current page is still here.');
                showNavigationNotice(message, status >= 500 ? () => navigateDashboard(requestedUrl.href, options) : null, {
                    title: status === 401 ? t('Sign-in required') : status === 403 ? t('Access unavailable') : status === 404 ? t('Page unavailable') : t('Page could not open'),
                    type: status >= 500 ? "error" : "warning"
                });
                return;
            }

            const responseUrl = new URL(response.url, window.location.origin);
            if (!isDashboardUrl(responseUrl)) {
                window.location.assign(responseUrl.href);
                return;
            }
            const contentType = response.headers?.get?.("content-type") || "";
            if (contentType && !contentType.toLocaleLowerCase().includes("text/html")) {
                window.location.assign(responseUrl.href);
                return;
            }

            const responseHtml = await response.text();
            if (sequence !== navigationSequence || controller.signal.aborted) return;

            const nextDocument = new DOMParser().parseFromString(responseHtml, "text/html");
            const nextContent = nextDocument.querySelector(".dashboard-page-content");
            if (!nextContent) throw new Error("The destination is not a dashboard page");
            const scripts = collectPageScripts(nextDocument);
            nextContent.querySelectorAll("script").forEach((script) => script.remove());

            const applyUpdate = () => {
                if (sequence !== navigationSequence || controller.signal.aborted) return false;

                if (options.historyMode !== "pop") {
                    window.history.replaceState(
                        { ...(window.history.state || {}), hrmsDashboard: true, scroll: currentScroll },
                        "",
                        window.location.href);
                }

                const currentIndicator = !reduceMotion.matches && currentCycleIndicator();
                const previousBounds = currentIndicator ? cycleBounds(currentIndicator) : null;
                pageContent.replaceChildren(...[...nextContent.childNodes]
                    .map((node) => document.importNode(node, true)));
                const nextIndicator = previousBounds && currentCycleIndicator();
                if (nextIndicator) slideCycleIndicator(nextIndicator, previousBounds);
                window.hrmsToast?.process(pageContent);
                document.title = nextDocument.title || document.title;

                if (options.historyMode !== "pop") {
                    window.history.pushState(
                        { hrmsDashboard: true, scroll: destinationScroll },
                        "",
                        responseUrl.href);
                }

                syncSidebarSelection(responseUrl, nextDocument);
                renderedNavigationUrl = responseUrl.href;
                const returnUrl = shell.querySelector("[data-theme-form] input[name='returnUrl']");
                if (returnUrl) returnUrl.value = responseUrl.pathname + responseUrl.search;
                return true;
            };

            let updateApplied = false;
            if (options.useViewTransition !== false && document.startViewTransition && !reduceMotion.matches) {
                let updateError = null;
                const applyTransitionUpdate = () => {
                    try {
                        updateApplied = applyUpdate();
                    } catch (error) {
                        updateError = error;
                        throw error;
                    }
                };

                try {
                    const transition = document.startViewTransition(applyTransitionUpdate);
                    transition.finished.catch(() => { });
                    await transition.updateCallbackDone;
                } catch (error) {
                    if (updateError) throw updateError;
                    if (!updateApplied) updateApplied = applyUpdate();
                }
            } else {
                updateApplied = applyUpdate();
            }

            if (!updateApplied || sequence !== navigationSequence || controller.signal.aborted) return;
            contentUpdated = true;
            await runPageScripts(scripts);
            if (sequence !== navigationSequence || controller.signal.aborted) return;
            restoreScrollState(destinationScroll);
            focusUpdatedContent(samePath);
            document.dispatchEvent(new CustomEvent("hrms:page-ready", { detail: { url: responseUrl.href } }));
        } catch (error) {
            if (error?.name === "AbortError" || sequence !== navigationSequence) return;
            if (contentUpdated) {
                showNavigationNotice(t('The page opened, but some controls could not load. Reload the page before using them.'),
                    () => window.location.reload(), { title: t('Page controls unavailable'), type: "warning", actionLabel: t('Reload page') });
                return;
            }
            showNavigationNotice(
                t('The HRMS server did not respond. Your current page is still open, so no information was lost.'),
                () => navigateDashboard(requestedUrl.href, options));
        } finally {
            if (sequence === navigationSequence) {
                const currentIndicator = !contentUpdated && currentCycleIndicator();
                if (currentIndicator && cycleIndicatorAnimations.has(currentIndicator))
                    slideCycleIndicator(currentIndicator, cycleBounds(currentIndicator));
                navigationController = null;
                pendingNavigationUrl = null;
                dashboardMain?.classList.remove("is-navigating");
                pageContent.removeAttribute("aria-busy");
            }
        }
    }

    async function submitDashboardForm(form, submitter) {
        if (!pageContent || !window.fetch || form.dataset.smoothSubmitting === "true") return;

        const requestedUrl = new URL(form.action || window.location.href, window.location.href);
        if (!isDashboardUrl(requestedUrl)) return;

        const currentScroll = captureScrollState();
        const preserveContext = form.matches("[data-requisition-form]") || form.matches("[data-interview-form]");
        // Anchor the unchanged request fields, even when a new status row is inserted.
        const anchorTop = preserveContext ? form.querySelector(".company-form-grid")?.getBoundingClientRect().top : null;
        const focusedName = preserveContext ? document.activeElement?.getAttribute("name") : null;
        const sequence = ++navigationSequence;
        const data = new FormData(form);
        if (submitter?.name && !data.has(submitter.name)) {
            data.append(submitter.name, submitter.value);
        }

        navigationController?.abort();
        const controller = new AbortController();
        navigationController = controller;
        clearNavigationNotice();
        form.dataset.smoothSubmitting = "true";
        if (submitter) submitter.disabled = true;
        if (!preserveContext) dashboardMain?.classList.add("is-navigating");
        pageContent.setAttribute("aria-busy", "true");

        try {
            const response = await window.fetch(requestedUrl.href, {
                method: form.method || "POST",
                body: data,
                credentials: "same-origin",
                signal: controller.signal,
                headers: {
                    Accept: "text/html",
                    "X-Requested-With": "HRMS-Smooth-Navigation"
                }
            });
            if (sequence !== navigationSequence || controller.signal.aborted) return;
            if (!response.ok) throw new Error(`Save failed with ${response.status}`);

            const responseUrl = new URL(response.url, window.location.origin);
            if (!isDashboardUrl(responseUrl)) {
                window.location.assign(responseUrl.href);
                return;
            }
            const contentType = response.headers?.get?.("content-type") || "";
            if (contentType && !contentType.toLocaleLowerCase().includes("text/html")) {
                window.location.assign(responseUrl.href);
                return;
            }

            const responseHtml = await response.text();
            if (sequence !== navigationSequence || controller.signal.aborted) return;
            const nextDocument = new DOMParser().parseFromString(responseHtml, "text/html");
            const nextContent = nextDocument.querySelector(".dashboard-page-content");
            if (!nextContent) throw new Error("The save response is not a dashboard page");
            const scripts = collectPageScripts(nextDocument);
            nextContent.querySelectorAll("script").forEach((script) => script.remove());

            const currentEditorPage = preserveContext ? pageContent.querySelector(".recruitment-page") : null;
            const nextEditorPage = nextContent.querySelector(".recruitment-page");
            const stayInEditor = preserveContext && responseUrl.pathname === requestedUrl.pathname
                && !!(nextContent.querySelector("[data-requisition-form]") || nextContent.querySelector("[data-interview-form]")) && !!currentEditorPage && !!nextEditorPage;
            const destinationScroll = response.redirected && !stayInEditor
                ? { x: 0, y: 0, elements: {} }
                : { ...currentScroll };
            const applyUpdate = () => {
                if (sequence !== navigationSequence || controller.signal.aborted) return;
                if (response.redirected) {
                    window.history.replaceState(
                        { ...(window.history.state || {}), hrmsDashboard: true, scroll: currentScroll },
                        "",
                        window.location.href);
                }

                if (stayInEditor) {
                    // Keep the page wrapper and its loaded CSS in place. Replacing
                    // stylesheet links can briefly unstyle the sticky tracker/form.
                    currentEditorPage.replaceChildren(...[...nextEditorPage.childNodes]
                        .map((node) => document.importNode(node, true)));
                    window.__hrmsRequisitionProgress?.prepareConnections?.();
                } else {
                    pageContent.replaceChildren(...[...nextContent.childNodes]
                        .map((node) => document.importNode(node, true)));
                }
                window.hrmsToast?.process(pageContent);
                document.title = nextDocument.title || document.title;

                if (stayInEditor) {
                    const nextAnchor = pageContent.querySelector("[data-requisition-form] .company-form-grid");
                    if (anchorTop != null && nextAnchor) {
                        const actualScroll = captureScrollState();
                        destinationScroll.y = Math.max(0, actualScroll.y + nextAnchor.getBoundingClientRect().top - anchorTop);
                    }
                    // Restore before paint, not after external page scripts have loaded.
                    restoreScrollState(destinationScroll, true);
                }

                if (response.redirected && responseUrl.href !== window.location.href) {
                    window.history.pushState(
                        { hrmsDashboard: true, scroll: destinationScroll },
                        "",
                        responseUrl.href);
                }

                syncSidebarSelection(responseUrl, nextDocument);
                renderedNavigationUrl = responseUrl.href;
                const returnUrl = shell.querySelector("[data-theme-form] input[name='returnUrl']");
                if (returnUrl) returnUrl.value = responseUrl.pathname + responseUrl.search;
            };

            if (!stayInEditor && document.startViewTransition && !reduceMotion.matches) {
                const transition = document.startViewTransition(applyUpdate);
                transition.finished.catch(() => { });
                await transition.updateCallbackDone;
            } else {
                applyUpdate();
            }

            if (sequence !== navigationSequence || controller.signal.aborted) return;
            await runPageScripts(scripts);
            if (sequence !== navigationSequence || controller.signal.aborted) return;
            restoreScrollState(destinationScroll, stayInEditor);

            const validationSummary = pageContent.querySelector(".company-validation-summary");
            if (stayInEditor) {
                const editor = pageContent.querySelector("#requisition-editor");
                const nextFocus = focusedName ? [...pageContent.querySelectorAll("[name]")]
                    .find(element => element.getAttribute("name") === focusedName && !element.disabled && element.type !== "hidden") : null;
                if (nextFocus) nextFocus.focus({ preventScroll: true });
                else if (editor) {
                    editor.setAttribute("tabindex", "-1");
                    editor.focus({ preventScroll: true });
                    editor.addEventListener("blur", () => editor.removeAttribute("tabindex"), { once: true });
                }
            } else if (!response.redirected && validationSummary?.textContent.trim()
                && !validationSummary.dataset.hrmsToastProcessed) {
                validationSummary.setAttribute("tabindex", "-1");
                validationSummary.focus({ preventScroll: true });
                validationSummary.scrollIntoView({
                    block: "nearest",
                    behavior: reduceMotion.matches ? "auto" : "smooth"
                });
            } else {
                focusUpdatedContent(false);
            }

            document.dispatchEvent(new CustomEvent("hrms:page-ready", { detail: { url: responseUrl.href } }));
        } catch (error) {
            if (error?.name === "AbortError" || sequence !== navigationSequence) return;
            showNavigationNotice(
                t('The server did not confirm the save. Your form is still here; check the record status before submitting again.'));
        } finally {
            if (form.isConnected) {
                delete form.dataset.smoothSubmitting;
                if (submitter) submitter.disabled = false;
            }
            if (sequence === navigationSequence) {
                navigationController = null;
                dashboardMain?.classList.remove("is-navigating");
                pageContent.removeAttribute("aria-busy");
            }
        }
    }

    document.addEventListener("click", (event) => {
        if (event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
        const link = event.target.closest("a[href]");
        if (!link || link.target || link.hasAttribute("download") || link.dataset.smoothNavigation === "off") return;

        const url = new URL(link.href, window.location.href);
        if (!isDashboardUrl(url)) return;
        if (url.pathname === window.location.pathname && url.search === window.location.search && url.hash) return;

        event.preventDefault();
        setMobileOpen(false);
        if (url.href === window.location.href) return;
        navigateDashboard(url.href, {
            useViewTransition: !link.closest('.sidebar-navigation, [data-page-transition="off"]'),
            cycleSegment: link.hasAttribute("data-cycle-segment") ? link : null
        });
    });

    document.addEventListener("submit", (event) => {
        if (event.defaultPrevented) return;
        const form = event.target;
        if (!(form instanceof HTMLFormElement)) return;
        if (!pageContent.contains(form) || form.dataset.smoothNavigation === "off") return;

        const method = form.method.toLocaleLowerCase();
        if (method === "post" && (form.hasAttribute("data-smooth-submit") || form.matches("[data-interview-form]"))) {
            event.preventDefault();
            submitDashboardForm(form, event.submitter);
            return;
        }
        if (method !== "get") return;

        const url = new URL(form.action || window.location.href, window.location.href);
        if (!isDashboardUrl(url)) return;
        const data = new FormData(form, event.submitter || undefined);
        url.search = new URLSearchParams([...data.entries()].map(([key, value]) => [key, String(value)])).toString();
        event.preventDefault();
        navigateDashboard(url.href);
    });

    window.addEventListener("popstate", (event) => {
        navigateDashboard(window.location.href, {
            historyMode: "pop",
            restoreScroll: event.state?.scroll
        });
    });
    window.addEventListener("scroll", queueScrollState, { passive: true });
    document.addEventListener("scroll", queueScrollState, { passive: true, capture: true });

    const setupDashboardHighlights = (root = document) => {
        root.querySelectorAll("[data-dashboard-highlights]:not([data-dashboard-ready])").forEach((carousel) => {
            carousel.dataset.dashboardReady = "true";

            const slides = [...carousel.querySelectorAll("[data-dashboard-slide]")];
            const dots = [...carousel.querySelectorAll("[data-dashboard-dot]")];
            const cards = [...carousel.querySelectorAll("[data-highlight-card]")];
            const previous = carousel.querySelector("[data-dashboard-previous]");
            const next = carousel.querySelector("[data-dashboard-next]");
            const status = carousel.querySelector("[data-dashboard-status]");
            if (slides.length < 2) return;

            let currentIndex = 0;
            let timerId;
            let paused = false;

            const showSlide = (requestedIndex) => {
                currentIndex = (requestedIndex + slides.length) % slides.length;
                slides.forEach((slide, index) => {
                    const current = index === currentIndex;
                    slide.classList.toggle("is-current", current);
                    slide.setAttribute("aria-hidden", (!current).toString());
                    slide.toggleAttribute("inert", !current);
                });
                dots.forEach((dot, index) => {
                    const current = index === currentIndex;
                    dot.classList.toggle("is-current", current);
                    dot.setAttribute("aria-selected", current.toString());
                });
                if (status) status.textContent = t('Highlight {0} of {1}', currentIndex + 1, slides.length);
            };

            const scheduleNext = () => {
                window.clearTimeout(timerId);
                if (reduceMotion.matches || paused || document.hidden || !carousel.isConnected) return;
                timerId = window.setTimeout(() => {
                    showSlide(currentIndex + 1);
                    scheduleNext();
                }, 6000);
            };

            dots.forEach((dot, index) => {
                dot.addEventListener("click", () => {
                    showSlide(index);
                    scheduleNext();
                });
            });
            previous?.addEventListener("click", () => {
                showSlide(currentIndex - 1);
                scheduleNext();
            });
            next?.addEventListener("click", () => {
                showSlide(currentIndex + 1);
                scheduleNext();
            });
            cards.forEach((card) => {
                const index = Number.parseInt(card.dataset.highlightCard || "", 10);
                if (Number.isNaN(index)) return;
                card.addEventListener("pointerenter", () => showSlide(index));
                card.addEventListener("focus", () => showSlide(index));
            });

            carousel.addEventListener("pointerenter", () => {
                paused = true;
                window.clearTimeout(timerId);
            });
            carousel.addEventListener("pointerleave", () => {
                paused = false;
                scheduleNext();
            });
            carousel.addEventListener("focusin", () => {
                paused = true;
                window.clearTimeout(timerId);
            });
            carousel.addEventListener("focusout", (event) => {
                if (carousel.contains(event.relatedTarget)) return;
                paused = false;
                scheduleNext();
            });
            carousel.addEventListener("keydown", (event) => {
                if (event.key !== "ArrowLeft" && event.key !== "ArrowRight") return;
                event.preventDefault();
                showSlide(currentIndex + (event.key === "ArrowRight" ? 1 : -1));
                scheduleNext();
            });

            const handleVisibilityChange = () => {
                if (!carousel.isConnected) {
                    window.clearTimeout(timerId);
                    document.removeEventListener("visibilitychange", handleVisibilityChange);
                    return;
                }
                scheduleNext();
            };
            document.addEventListener("visibilitychange", handleVisibilityChange);

            showSlide(0);
            scheduleNext();
        });
    };

    const setupDashboardSectionActions = (root = document) => {
        root.querySelectorAll("[data-dashboard-section-target]:not([data-dashboard-section-ready])").forEach((link) => {
            link.dataset.dashboardSectionReady = "true";
            link.addEventListener("click", (event) => {
                if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;

                const targetId = link.dataset.dashboardSectionTarget;
                const target = targetId ? document.getElementById(targetId) : null;
                if (!target) return;

                event.preventDefault();
                const revealCard = targetId === "module-overview"
                    ? target.querySelector(".module-overview-card")
                    : target;

                target.setAttribute("tabindex", "-1");
                target.scrollIntoView({
                    behavior: reduceMotion.matches ? "auto" : "smooth",
                    block: targetId === "access-details" ? "center" : "start"
                });
                target.focus({ preventScroll: true });

                if (revealCard) {
                    revealCard.classList.remove("is-section-revealed");
                    window.requestAnimationFrame(() => revealCard.classList.add("is-section-revealed"));
                    window.setTimeout(() => revealCard.classList.remove("is-section-revealed"), 1100);
                }

                window.history.replaceState(window.history.state, "", `#${targetId}`);
            });
        });
    };

    setupDashboardHighlights();
    setupDashboardSectionActions();
    document.addEventListener("hrms:page-ready", () => {
        setupDashboardHighlights(pageContent);
        setupDashboardSectionActions(pageContent);
    });

    // Automatic idle session expiration watcher
    const sessionTimeoutMinutesAttr = document.documentElement.dataset.sessionTimeoutMinutes;
    const sessionTimeoutMinutes = parseInt(sessionTimeoutMinutesAttr, 10);
    if (!isNaN(sessionTimeoutMinutes) && sessionTimeoutMinutes > 0) {
        let lastActivity = Date.now();
        const idleLimitMs = sessionTimeoutMinutes * 60 * 1000;

        const updateActivity = () => {
            lastActivity = Date.now();
        };

        ["mousemove", "mousedown", "keydown", "scroll", "touchstart"].forEach((evt) => {
            window.addEventListener(evt, updateActivity, { passive: true });
        });

        window.setInterval(() => {
            if (Date.now() - lastActivity >= idleLimitMs) {
                window.location.href = "/Login?reason=timeout";
            }
        }, 10000);
    }

    rememberCurrentScroll();
    window.requestAnimationFrame(() => shell.classList.add("smooth-navigation-ready"));
})();
