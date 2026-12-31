(() => {
    const shell = document.querySelector("[data-dashboard-shell]");
    if (!shell) return;

    // Give mouse and keyboard users the same temporary highlight on interactive cards.
    const pressCardSelector = "button[data-dashboard-press-card], .appraisal-metric-grid :is(a, button).appraisal-metric";
    const metricSelector = ".appraisal-metric-grid > :is(a, button).appraisal-metric";
    let pressedMetric;
    const metricObserver = new MutationObserver(() => {
        if (!pressedMetric || pressedMetric.element.isConnected) return;
        if (location.pathname !== pressedMetric.path) {
            clearMetricPress();
            return;
        }
        const replacement = [...shell.querySelectorAll(metricSelector)].find(tile =>
            tile.querySelector(".appraisal-metric-label")?.textContent === pressedMetric.label);
        if (replacement) {
            pressedMetric.element = replacement;
            replacement.setAttribute("data-metric-pressed", "");
        }
    });
    function clearMetricPress() {
        pressedMetric?.element.removeAttribute("data-metric-pressed");
        pressedMetric = null;
        metricObserver.disconnect();
    }

    shell.addEventListener("pointerdown", event => {
        if (pressedMetric && !pressedMetric.element.contains(event.target)) clearMetricPress();
        const card = document.activeElement;
        if (card?.matches(pressCardSelector) && !card.contains(event.target)) card.blur();
    }, true);
    shell.addEventListener("click", event => {
        if (!event.detail || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
        const card = event.target.closest(pressCardSelector);
        if (!card || card.disabled) return;
        if (card.matches(metricSelector)) {
            clearMetricPress();
            pressedMetric = {
                element: card,
                label: card.querySelector(".appraisal-metric-label")?.textContent,
                path: location.pathname
            };
            card.setAttribute("data-metric-pressed", "");
            metricObserver.observe(shell, { childList: true, subtree: true });
        }
        if (document.activeElement !== card) card.focus({ preventScroll: true });
    }, true);
    shell.addEventListener("keydown", event => {
        if (event.key === "Escape" || event.key === "Tab") clearMetricPress();
    }, true);
    window.addEventListener("popstate", clearMetricPress);

    function animateMetricCounts() {
        if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) return;
        shell.querySelectorAll('[data-appraisal-count]:not([aria-hidden])').forEach(counter => {
            const total = Number(counter.textContent.trim());
            if (!Number.isInteger(total) || total <= 0) return;
            const readable = document.createElement('span');
            readable.className = 'visually-hidden';
            readable.textContent = counter.textContent;
            counter.after(readable);
            counter.setAttribute('aria-hidden', 'true');
            const start = performance.now();
            const tick = now => {
                if (!counter.isConnected) return;
                const fraction = Math.min(1, (now - start) / 280);
                counter.textContent = String(Math.round(total * (1 - (1 - fraction) ** 3)));
                if (fraction < 1) requestAnimationFrame(tick);
            };
            requestAnimationFrame(tick);
        });
    }
    animateMetricCounts();
    document.addEventListener("hrms:page-ready", animateMetricCounts);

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
                const match = link.dataset.assignedEmpty !== "true" && (!query || normalize(link.dataset.navSearch || "").includes(query));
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

    document.addEventListener("keydown", (event) => {
        if ((event.metaKey || event.ctrlKey) && event.key.toLocaleLowerCase() === "k") {
            event.preventDefault();
            search?.focus();
        }
        if (event.key === "Escape") {
            document.querySelectorAll(".profile-menu[open]").forEach((menu) => {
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
        document.querySelectorAll(".profile-menu[open]").forEach((menu) => {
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
    let restoringHistory = false;
    const scrolledElements = new Set();
    const initialScroll = window.history.state?.scroll;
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
        document.querySelectorAll("[data-smooth-scroll-key]").forEach(element => {
            const key = element.dataset.smoothScrollKey;
            if (key) elements[key] = { top: element.scrollTop, left: element.scrollLeft };
        });
        const containers = [];
        for (const element of scrolledElements) {
            if (!element.isConnected || !pageContent?.contains(element)) {
                scrolledElements.delete(element);
                continue;
            }
            if (element.dataset.smoothScrollKey || (!element.scrollTop && !element.scrollLeft)) continue;
            const path = [];
            for (let current = element; current !== pageContent; current = current.parentElement) {
                path.unshift(Array.prototype.indexOf.call(current.parentElement.children, current));
            }
            containers.push({ path, tag: element.tagName, className: element.getAttribute("class"), top: element.scrollTop, left: element.scrollLeft });
        }
        const filters = Object.create(null);
        document.dispatchEvent(new CustomEvent("hrms:capture-return-filters", { detail: filters }));
        return {
            x: dashboardMain?.scrollLeft ?? window.scrollX,
            y: dashboardMain?.scrollTop ?? window.scrollY,
            elements, containers, filters,
            context: shell.dataset.navigationContext
        };
    };

    const rememberCurrentScroll = () => {
        if (restoringHistory) return;
        const state = { ...(window.history.state || {}), hrmsDashboard: true, scroll: captureScrollState() };
        if (window.hrmsReturn) state.hrmsReturn = window.hrmsReturn.metadata();
        window.history.replaceState(state, "", window.location.href);
    };

    const queueScrollState = (event) => {
        if (event.target?.nodeType === 1 && pageContent?.contains(event.target)) scrolledElements.add(event.target);
        if (scrollStateQueued || restoringHistory) return;
        scrollStateQueued = true;
        window.requestAnimationFrame(() => {
            scrollStateQueued = false;
            rememberCurrentScroll();
        });
    };

    const restoreScrollState = (state, immediate = false) => {
        const scroll = state?.context && state.context !== shell.dataset.navigationContext ? {} : state || {};
        const restore = () => {
            if (scroll.filters) document.dispatchEvent(new CustomEvent("hrms:restore-return-filters", { detail: scroll.filters }));
            const keyed = [...document.querySelectorAll("[data-smooth-scroll-key]")];
            Object.entries(scroll.elements || {}).forEach(([key, position]) => {
                const element = keyed.find(candidate => candidate.dataset.smoothScrollKey === key);
                if (element) {
                    element.scrollTop = position.top;
                    element.scrollLeft = position.left;
                }
            });
            for (const position of scroll.containers ?? []) {
                const element = position.path.reduce((node, index) => node?.children[index], pageContent);
                if (element?.tagName !== position.tag || element.getAttribute("class") !== position.className) continue;
                element.scrollTop = position.top;
                element.scrollLeft = position.left;
                scrolledElements.add(element);
            }
            (dashboardMain ?? window).scrollTo({ left: scroll.x || 0, top: scroll.y || 0, behavior: "instant" });
        };
        if (immediate) restore();
        else window.requestAnimationFrame(restore);
    };

    // Dedicated Razor pages declare the module they represent. Their URL often
    // differs from the /module/... sidebar link after a redirect. Use that
    // identity rather than guessing from a path, scope, record ID or handler.
    const syncAssignedSidebar = (source) => {
        const nextNav = source.querySelector("[data-sidebar-navigation]");
        if (!nextNav || !navScroller) return;
        const nextRows = new Map([...nextNav.querySelectorAll("[data-assigned-module]")].map(link => [link.dataset.assignedModule, link]));
        for (const link of navScroller.querySelectorAll("[data-assigned-module]")) {
            const nextLink = nextRows.get(link.dataset.assignedModule);
            const row = link.closest(".nav-menu-row");
            row.dataset.assignedEmpty = nextLink?.closest(".nav-menu-row").dataset.assignedEmpty ?? "true";
            const group = row.closest("[data-assigned-only]");
            if (group) group.dataset.assignedEmpty = row.dataset.assignedEmpty;
            const count = link.querySelector("[data-assigned-count]");
            const nextCount = nextLink?.querySelector("[data-assigned-count]");
            if (count && nextCount) {
                count.textContent = nextCount.textContent;
                count.setAttribute("aria-label", nextCount.getAttribute("aria-label"));
            }
        }
        filterNavigation(normalize(search?.value ?? ""));
    };

    const syncSidebarSelection = (url, source = pageContent) => {
        syncAssignedSidebar(source);
        const marker = source.querySelector("[data-sidebar-current-module]");
        const module = marker?.dataset.sidebarCurrentModule?.trim().toLowerCase();
        const dashboard = marker?.dataset.sidebarIsDashboard === "true";
        const links = [...shell.querySelectorAll(".sidebar-navigation a[href]:not([data-my-space-pin-link])")];
        let activeLink = null;
        if (marker) {
            if (module) {
                activeLink = links.find(link => {
                    const path = new URL(link.href, window.location.origin).pathname.replace(/\/$/, "").toLowerCase();
                    return link.dataset.assignedModule === module || path.endsWith(`/module/${module}`);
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
        const activeSection = activeLink?.closest("[data-nav-section]");
        if (activeSection) activeSection.open = true;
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
            return !path.endsWith("/js/dashboard.js") && !path.endsWith("/js/dashboard-return.js") &&
                !path.endsWith("/js/dashboard-toasts.js");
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
            if (options.historyMode === "pop" && window.location.href !== renderedNavigationUrl) {
                if (!window.hrmsReturn?.rollback(renderedNavigationUrl)) {
                    window.history.pushState({
                        hrmsDashboard: true, scroll: captureScrollState(), hrmsReturn: window.hrmsReturn?.metadata()
                    }, "", renderedNavigationUrl);
                }
            }
            return;
        }

        const sourceUrl = window.location.href;
        const samePath = requestedUrl.pathname === window.location.pathname;
        const currentScroll = captureScrollState();
        const destinationScroll = options.restoreScroll
            || (samePath || options.slidingTab ? currentScroll : { x: 0, y: 0, elements: {} });
        const sequence = ++navigationSequence;

        navigationController?.abort();
        const controller = new AbortController();
        navigationController = controller;
        pendingNavigationUrl = requestedUrl.href;
        clearNavigationNotice();
        dashboardMain?.classList.add("is-navigating");
        pageContent.setAttribute("aria-busy", "true");

        let contentUpdated = false;
        const pendingTab = window.hrmsSlidingTabs?.begin(options.slidingTab, controller.signal);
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
                rememberCurrentScroll();
                window.hrmsReturn?.departure();
                window.location.assign(responseUrl.href);
                return;
            }
            const contentType = response.headers?.get?.("content-type") || "";
            if (contentType && !contentType.toLocaleLowerCase().includes("text/html")) {
                window.location.assign(responseUrl.href);
                return;
            }

            if (requestedUrl.hash && requestedUrl.pathname === responseUrl.pathname) responseUrl.hash = requestedUrl.hash;
            const responseHtml = await response.text();
            if (sequence !== navigationSequence || controller.signal.aborted) return;

            const nextDocument = new DOMParser().parseFromString(responseHtml, "text/html");
            const nextContent = nextDocument.querySelector(".dashboard-page-content");
            if (!nextContent) throw new Error("The destination is not a dashboard page");
            const scripts = collectPageScripts(nextDocument);
            nextContent.querySelectorAll("script").forEach((script) => script.remove());
            const tabTransition = options.slidingTab || options.historyMode === "pop"
                ? await window.hrmsSlidingTabs?.prepare(pageContent, nextContent, controller.signal, pendingTab)
                : null;
            if (sequence !== navigationSequence || controller.signal.aborted) return;

            const applyUpdate = () => {
                if (sequence !== navigationSequence || controller.signal.aborted) return false;

                if (options.historyMode !== "pop") {
                    window.history.replaceState(
                        { ...(window.history.state || {}), hrmsDashboard: true, scroll: currentScroll, hrmsReturn: window.hrmsReturn?.metadata() },
                        "",
                        window.location.href);
                }

                const currentIndicator = !reduceMotion.matches && currentCycleIndicator();
                const previousBounds = currentIndicator ? cycleBounds(currentIndicator) : null;
                pageContent.replaceChildren(...[...nextContent.childNodes]
                    .map((node) => document.importNode(node, true)));
                const nextIndicator = previousBounds && currentCycleIndicator();
                if (nextIndicator) slideCycleIndicator(nextIndicator, previousBounds);
                if (tabTransition) window.hrmsSlidingTabs.finish(pageContent, tabTransition);
                window.hrmsToast?.process(pageContent);
                document.title = nextDocument.title || document.title;

                if (options.historyMode !== "pop") {
                    window.history.pushState(
                        { hrmsDashboard: true, scroll: destinationScroll, hrmsReturn: window.hrmsReturn?.next(sourceUrl, options.refinement && samePath && responseUrl.pathname === requestedUrl.pathname) },
                        "",
                        responseUrl.href);
                }

                window.hrmsReturn?.activate(window.history.state);
                syncSidebarSelection(responseUrl, nextDocument);
                const nextBadge = nextDocument.querySelector("[data-announcement-unread-badge]");
                const currentBadge = document.querySelector("[data-announcement-unread-badge]");
                if (currentBadge && nextBadge) {
                    currentBadge.textContent = nextBadge.textContent;
                    currentBadge.hidden = nextBadge.hidden;
                } else if (currentBadge && !nextBadge) {
                    currentBadge.remove();
                } else if (!currentBadge && nextBadge) {
                    const targetLink = document.querySelector('.dashboard-sidebar a[href*="/communications/announcements"]');
                    if (targetLink) targetLink.appendChild(document.importNode(nextBadge, true));
                }
                renderedNavigationUrl = responseUrl.href;
                return true;
            };

            let updateApplied = false;
            if (!tabTransition && options.useViewTransition !== false && document.startViewTransition && !reduceMotion.matches) {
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
            const focusTarget = options.focusId && document.getElementById(options.focusId);
            if (focusTarget && pageContent.contains(focusTarget)) focusTarget.focus({ preventScroll: true });
            else if (!tabTransition) focusUpdatedContent(samePath);
            document.dispatchEvent(new CustomEvent("hrms:page-ready", { detail: { url: responseUrl.href } }));
            restoreScrollState(destinationScroll);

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
            pendingTab?.reset();
            if (sequence === navigationSequence) {
                const currentIndicator = !contentUpdated && currentCycleIndicator();
                if (currentIndicator && cycleIndicatorAnimations.has(currentIndicator))
                    slideCycleIndicator(currentIndicator, cycleBounds(currentIndicator));
                navigationController = null;
                pendingNavigationUrl = null;
                if (!contentUpdated && options.historyMode === "pop") window.hrmsReturn?.rollback(renderedNavigationUrl);
                dashboardMain?.classList.remove("is-navigating");
                pageContent.removeAttribute("aria-busy");
            }
        }
    }

    window.hrmsDashboardNavigate = navigateDashboard;

    async function submitDashboardForm(form, submitter) {
        if (!pageContent || !window.fetch || form.dataset.smoothSubmitting === "true") return;

        // A control named "action" can mask the form.action property.
        const action = submitter?.getAttribute("formaction") ?? form.getAttribute("action");
        const requestedUrl = new URL(action || window.location.href, window.location.href);
        if (!isDashboardUrl(requestedUrl)) return;

        const currentScroll = captureScrollState();
        const preserveContext = form.matches("[data-requisition-form]") || form.matches("[data-interview-form]");
        const keepCyclePreview = form.dataset.appraisalCreateForm === "cycle-edit" && form.closest("[data-feedback-detail]");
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
        if (!preserveContext && !keepCyclePreview) dashboardMain?.classList.add("is-navigating");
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

            if (!response.redirected && form.hasAttribute("data-appraisal-create-form") &&
                !form.dispatchEvent(new CustomEvent("hrms:appraisal-create-invalid", {
                    bubbles: true, cancelable: true, detail: { content: nextContent }
                }))) return;

            if (response.redirected && keepCyclePreview &&
                !form.dispatchEvent(new CustomEvent("hrms:cycle-edit-saved", {
                    bubbles: true, cancelable: true, detail: { content: nextContent }
                }))) return;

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
                        { ...(window.history.state || {}), hrmsDashboard: true, scroll: currentScroll, hrmsReturn: window.hrmsReturn?.metadata() },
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
                        { hrmsDashboard: true, scroll: destinationScroll, hrmsReturn: window.hrmsReturn?.next(window.location.href, false) },
                        "",
                        responseUrl.href);
                    window.hrmsReturn?.activate(window.history.state);
                }

                syncSidebarSelection(responseUrl, nextDocument);
                renderedNavigationUrl = responseUrl.href;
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
            if (form.dataset.appraisalCreateForm === 'cycle-edit' && !form.dispatchEvent(
                new CustomEvent('hrms:cycle-edit-save-failed', { cancelable: true }))) return;
            showNavigationNotice(
                t('The server did not confirm the save. Your form is still here; check the record status before submitting again.'));
        } finally {
            if (form.isConnected) {
                delete form.dataset.smoothSubmitting;
                if (submitter) submitter.disabled = false;
                if (form.matches(".employee-edit-form")) form.dispatchEvent(new Event("hrms:employee-edit-save-settled"));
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
        if (!link || link.target || link.hasAttribute("download") || link.dataset.smoothNavigation === "off"
            || link.hasAttribute("data-announcement-preview-link")) return;

        const url = new URL(link.href, window.location.href);
        if (!isDashboardUrl(url)) return;
        if (url.pathname === window.location.pathname && url.search === window.location.search && url.hash) return;

        event.preventDefault();
        setMobileOpen(false);
        const slidingTab = link.matches('[data-sliding-tabs] [role="tab"]') ? link : null;
        if (url.href === window.location.href) {
            if (slidingTab) navigationController?.abort();
            return;
        }
        navigateDashboard(url.href, {
            useViewTransition: !link.closest('.sidebar-navigation, [data-page-transition="off"]'),
            slidingTab,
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
        navigateDashboard(url.href, { refinement: true });
    });

    window.addEventListener("popstate", async (event) => {
        if (window.hrmsReturn?.ignoreRollback(window.location.href)) return;
        if (!isDashboardUrl(new URL(window.location.href))) {
            window.hrmsReturn?.activate(event.state);
            return;
        }
        restoringHistory = true;
        try {
            await navigateDashboard(window.location.href, {
                historyMode: "pop",
                restoreScroll: event.state?.scroll
            });
        } finally {
            restoringHistory = false;
        }
    });
    window.addEventListener("pagehide", rememberCurrentScroll);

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

    if (initialScroll) {
        restoringHistory = true;
        window.addEventListener("load", () => {
            restoreScrollState(initialScroll, true);
            restoringHistory = false;
            rememberCurrentScroll();
        }, { once: true });
    } else {
        rememberCurrentScroll();
    }
    window.requestAnimationFrame(() => shell.classList.add("smooth-navigation-ready"));
})();
