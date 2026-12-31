(() => {
    if (window.workspaceDashboardBound) return;
    window.workspaceDashboardBound = true;

    const animateMetrics = () => {
        if (matchMedia("(prefers-reduced-motion: reduce)").matches) return;
        const observer = new IntersectionObserver(entries => {
            for (const { target, isIntersecting } of entries) {
                if (!isIntersecting) continue;
                observer.unobserve(target);
                const value = target.textContent.trim();
                const number = Number(value.replace(/[^0-9]/g, ""));
                if (!number) continue;
                const started = performance.now();
                const formatter = new Intl.NumberFormat(document.documentElement.lang || undefined);
                function frame(now) {
                    const progress = Math.min(1, (now - started) / 180);
                    target.textContent = progress === 1 ? value : formatter.format(Math.round(progress * number));
                    if (progress < 1 && target.isConnected) requestAnimationFrame(frame);
                }
                requestAnimationFrame(frame);
            }
        });
        document.querySelectorAll("[data-workspace-dashboard] [data-count-up]").forEach(metric => observer.observe(metric));
    };

    const tabStorageKey = () => `hrms:workspace-tab:${location.pathname}`;
    const WIDGET_KINDS = ["calendar", "metric", "attention", "panel"];
    let dragState = null;
    let drawerTab = "overview";
    let drawerQuery = "";
    let drawerShownOnly = false;
    let masonryObserver = null;
    let masonryRaf = 0;
    const masonryMedia = window.matchMedia("(min-width: 1024px)");

    const getRoot = () => document.querySelector("[data-workspace-dashboard]");
    const getDrawer = () => document.querySelector("[data-workspace-customize-panel]");
    const getBackdrop = () => document.querySelector("[data-workspace-customize-backdrop]");
    const portalDrawer = root => {
        // Remove any stale portaled drawer from an earlier smooth navigation
        document.querySelectorAll("[data-workspace-portal='true']").forEach(el => el.remove());
        const backdrop = root.querySelector("[data-workspace-customize-backdrop]");
        const panel = root.querySelector("[data-workspace-customize-panel]");
        if (backdrop) {
            backdrop.dataset.workspacePortal = "true";
            document.body.appendChild(backdrop);
        }
        if (panel) {
            panel.dataset.workspacePortal = "true";
            document.body.appendChild(panel);
        }
    };
    const getPrefsKey = root => root?.dataset.workspaceStorageKey || `hrms:dashboard-prefs:v2:${location.pathname}`;
    const emptyPrefs = () => ({ hidden: [], overviewPinned: [], overviewUnpinned: [], order: {} });
    const loadPrefs = root => {
        try {
            const raw = localStorage.getItem(getPrefsKey(root));
            if (!raw) return emptyPrefs();
            const parsed = JSON.parse(raw);
            return {
                hidden: Array.isArray(parsed?.hidden) ? parsed.hidden.filter(x => typeof x === "string") : [],
                overviewPinned: Array.isArray(parsed?.overviewPinned) ? parsed.overviewPinned.filter(x => typeof x === "string") : [],
                overviewUnpinned: Array.isArray(parsed?.overviewUnpinned) ? parsed.overviewUnpinned.filter(x => typeof x === "string") : [],
                order: parsed?.order && typeof parsed.order === "object" ? parsed.order : {}
            };
        } catch {
            return emptyPrefs();
        }
    };
    const savePrefs = (root, prefs) => {
        try {
            localStorage.setItem(getPrefsKey(root), JSON.stringify(prefs));
        } catch { }
    };
    const isShownOnOverview = (el, prefs) => {
        const id = el.dataset.widgetId;
        if (!id) return true;
        if (prefs.overviewPinned.includes(id)) return true;
        if (prefs.overviewUnpinned.includes(id)) return false;
        return el.dataset.overviewDefault === "true";
    };
    const isCardActiveForTab = (el, tab, hasTabs, prefs) => {
        const id = el.dataset.widgetId;
        if (!id) return true;
        if (prefs.hidden.includes(id)) return false;
        if (!hasTabs) return true;
        return tab === "overview" ? isShownOnOverview(el, prefs) : true;
    };
    const getKindWidgets = (root, kind) => {
        const direct = [...root.querySelectorAll(`[data-widget-container] > [data-widget-id][data-widget-kind="${kind}"]`)];
        if (direct.length > 0) return direct;
        const container = root.querySelector(`[data-widget-container="${kind}"]`);
        return container ? [...container.querySelectorAll(":scope > [data-widget-id]")] : [];
    };

    const captureDefaultOrder = root => {
        for (const kind of WIDGET_KINDS) {
            getKindWidgets(root, kind).forEach((el, index) => {
                if (!el.dataset.defaultIndex) el.dataset.defaultIndex = String(index);
            });
        }
    };
    const applyOrder = (root, prefs) => {
        for (const kind of WIDGET_KINDS) {
            const children = getKindWidgets(root, kind);
            if (children.length === 0) continue;
            const container = children[0].parentElement;
            if (!container) continue;
            const savedOrder = Array.isArray(prefs.order?.[kind]) ? prefs.order[kind] : null;
            if (!savedOrder || savedOrder.length === 0) {
                children.sort((a, b) => Number(a.dataset.defaultIndex || 0) - Number(b.dataset.defaultIndex || 0))
                    .forEach(el => container.appendChild(el));
                continue;
            }
            const byId = new Map(children.map(el => [el.dataset.widgetId, el]));
            const ordered = [];
            for (const id of savedOrder) {
                const el = byId.get(id);
                if (el) {
                    ordered.push(el);
                    byId.delete(id);
                }
            }
            const remaining = [...byId.values()].sort((a, b) => Number(a.dataset.defaultIndex || 0) - Number(b.dataset.defaultIndex || 0));
            for (const el of ordered.concat(remaining)) container.appendChild(el);
        }
    };

    const layoutMasonry = root => {
        if (!root) return;
        const ROW_UNIT = 4;
        const GAP = 16;
        const isTwoCol = masonryMedia.matches;
        root.querySelectorAll(".workspace-panels").forEach(group => {
            const cards = [...group.querySelectorAll(":scope > .workspace-panel")];
            const visibleCards = cards.filter(el => !el.hidden);
            if (!isTwoCol || visibleCards.length < 2) {
                group.classList.remove("is-masonry");
                cards.forEach(card => {
                    card.style.gridColumn = "";
                    card.style.gridRow = "";
                });
                return;
            }
            group.classList.add("is-masonry");
            cards.forEach(card => {
                if (card.hidden) {
                    card.style.gridColumn = "";
                    card.style.gridRow = "";
                }
            });
            const colEnds = [1, 1];
            for (const card of visibleCards) {
                const height = card.getBoundingClientRect().height;
                const span = Math.max(1, Math.ceil((height + GAP) / ROW_UNIT));
                if (card.dataset.panelSpan === "wide") {
                    const start = Math.max(colEnds[0], colEnds[1]);
                    card.style.gridColumn = "1 / -1";
                    card.style.gridRow = `${start} / span ${span}`;
                    colEnds[0] = start + span;
                    colEnds[1] = start + span;
                } else {
                    const col = colEnds[0] <= colEnds[1] ? 0 : 1;
                    const start = colEnds[col];
                    card.style.gridColumn = String(col + 1);
                    card.style.gridRow = `${start} / span ${span}`;
                    colEnds[col] = start + span;
                }
            }
        });
    };

    const scheduleMasonry = root => {
        if (masonryRaf) cancelAnimationFrame(masonryRaf);
        masonryRaf = requestAnimationFrame(() => {
            masonryRaf = 0;
            layoutMasonry(root || getRoot());
        });
    };

    const observeMasonry = root => {
        if (masonryObserver) {
            masonryObserver.disconnect();
            masonryObserver = null;
        }
        if (typeof ResizeObserver === "undefined" || !root) return;
        masonryObserver = new ResizeObserver(() => scheduleMasonry(root));
        root.querySelectorAll(".workspace-panels").forEach(group => {
            masonryObserver.observe(group);
            group.querySelectorAll(":scope > .workspace-panel").forEach(card => masonryObserver.observe(card));
        });
    };
    const applyWorkspaceView = (section, prefsOverride) => {
        const root = getRoot();
        if (!root) return;
        const prefs = prefsOverride || loadPrefs(root);
        const hiddenSet = new Set(prefs.hidden);
        const tabs = [...root.querySelectorAll("[data-workspace-tabs] [data-workspace-tab]")];
        const hasTabs = tabs.length > 1;
        const allowed = new Set(tabs.map(tab => tab.dataset.workspaceTab));
        const active = hasTabs && allowed.has(section) ? section : "overview";
        root.dataset.activeSection = active;
        for (const tab of tabs) {
            const selected = tab.dataset.workspaceTab === active;
            tab.classList.toggle("is-active", selected);
            tab.setAttribute("aria-pressed", String(selected));
        }

        root.querySelectorAll("[data-workspace-overview-only]").forEach(el => {
            const show = !hasTabs || active === "overview";
            el.hidden = !show;
            el.dataset.workspaceHidden = show ? "false" : "true";
        });

        let anyInActiveTab = false;
        let anyVisibleInTab = false;
        root.querySelectorAll("[data-workspace-section]").forEach(el => {
            const sec = el.dataset.workspaceSection || "overview";
            const widgetId = el.dataset.widgetId;
            const userHidden = Boolean(widgetId && hiddenSet.has(widgetId));
            const eligibleForTab = !hasTabs || active === "overview" || sec === active;
            if (eligibleForTab) anyInActiveTab = true;
            const inTab = !hasTabs || (active === "overview" ? isShownOnOverview(el, prefs) : sec === active);
            const visible = inTab && !userHidden;
            el.hidden = !visible;
            el.dataset.workspaceHidden = visible ? "false" : "true";
            if (visible) anyVisibleInTab = true;
        });

        root.querySelectorAll("[data-workspace-group]").forEach(group => {
            const visibleItems = [...group.querySelectorAll(":scope > [data-workspace-section]")].filter(el => !el.hidden);
            const count = visibleItems.length;
            group.hidden = count === 0;
            group.dataset.workspaceHidden = count === 0 ? "true" : "false";
            group.dataset.visibleCount = String(count);
            if (group.classList.contains("workspace-panels")) {
                group.querySelectorAll(":scope > .workspace-panel").forEach(p => { delete p.dataset.panelSpan; });
                if (active === "overview" && count === 3) {
                    const wideCandidate = visibleItems.find(p => p.querySelector(".workspace-line-svg, .workspace-columns")) || visibleItems[0];
                    if (wideCandidate) wideCandidate.dataset.panelSpan = "wide";
                }
            }
        });

        const allHiddenEl = root.querySelector("[data-workspace-all-hidden]");
        if (allHiddenEl) {
            const hasAttentionStrip = [...root.querySelectorAll("[data-workspace-overview-only]")].some(el => !el.hidden);
            allHiddenEl.hidden = !(anyInActiveTab && !anyVisibleInTab && !hasAttentionStrip);
        }

        const panel = getDrawer();
        const hiddenBadge = root.querySelector("[data-workspace-hidden-count]");
        if (hiddenBadge) {
            const permittedIds = new Set([...root.querySelectorAll("[data-widget-container] > [data-widget-id]")].map(el => el.dataset.widgetId));
            const count = [...hiddenSet].filter(id => permittedIds.has(id)).length;
            const suffix = panel?.dataset.labelHiddenSuffix || "hidden";
            hiddenBadge.textContent = count > 0 ? `${count} ${suffix}` : "";
            hiddenBadge.hidden = count === 0;
        }
        scheduleMasonry(root);
    };

    const getMatchingWidgets = (root, kind, tab, hasTabs, prefs, query, shownOnly) => {
        const q = query.trim().toLowerCase();
        return getKindWidgets(root, kind).filter(w => {
            if (hasTabs && tab !== "overview" && (w.dataset.workspaceSection || "overview") !== tab) return false;
            if (shownOnly && !isCardActiveForTab(w, tab, hasTabs, prefs)) return false;
            if (q) {
                const hay = `${w.dataset.widgetLabel || ""} ${w.dataset.widgetSectionLabel || ""}`.toLowerCase();
                if (!hay.includes(q)) return false;
            }
            return true;
        });
    };

    const renderCustomizeDrawer = () => {
        const root = getRoot();
        const panel = getDrawer();
        if (!root || !panel) return;
        const prefs = loadPrefs(root);
        const tabs = [...root.querySelectorAll("[data-workspace-tabs] [data-workspace-tab]")];
        const hasTabs = tabs.length > 1;
        const activeTab = hasTabs ? drawerTab : "overview";
        const upLabel = panel.dataset.labelMoveUp || "Move up";
        const downLabel = panel.dataset.labelMoveDown || "Move down";

        panel.querySelectorAll("[data-drawer-tab]").forEach(btn => {
            const sel = btn.dataset.drawerTab === activeTab;
            btn.classList.toggle("is-active", sel);
            btn.setAttribute("aria-selected", String(sel));
        });

        const shownOnlyBtn = panel.querySelector("[data-customize-shown-only]");
        if (shownOnlyBtn) {
            shownOnlyBtn.classList.toggle("is-active", drawerShownOnly);
            shownOnlyBtn.setAttribute("aria-pressed", String(drawerShownOnly));
        }

        let totalRendered = 0;
        for (const kind of WIDGET_KINDS) {
            const wrap = panel.querySelector(`[data-customize-group-wrap="${kind}"]`);
            const list = panel.querySelector(`[data-customize-list="${kind}"]`);
            const countEl = panel.querySelector(`[data-customize-group-count="${kind}"]`);
            if (!wrap || !list) continue;

            const tabAll = getMatchingWidgets(root, kind, activeTab, hasTabs, prefs, "", false);
            const widgets = getMatchingWidgets(root, kind, activeTab, hasTabs, prefs, drawerQuery, drawerShownOnly);
            wrap.hidden = widgets.length === 0;
            totalRendered += widgets.length;

            if (countEl) {
                const activeCount = tabAll.filter(w => isCardActiveForTab(w, activeTab, hasTabs, prefs)).length;
                countEl.textContent = `${activeCount}/${tabAll.length}`;
            }
            list.replaceChildren();

            widgets.forEach((widget, idx) => {
                const id = widget.dataset.widgetId;
                const label = widget.dataset.widgetLabel || id;
                const secLabel = widget.dataset.widgetSectionLabel || "";
                const isOn = isCardActiveForTab(widget, activeTab, hasTabs, prefs);

                const row = document.createElement("div");
                row.className = "workspace-drawer-item" + (isOn ? "" : " is-off");
                row.draggable = widgets.length > 1;
                row.dataset.customizeId = id;
                row.dataset.customizeKind = kind;

                if (widgets.length > 1) {
                    const grip = document.createElement("span");
                    grip.className = "workspace-customize-grip";
                    grip.setAttribute("aria-hidden", "true");
                    grip.textContent = "⋮⋮";
                    row.appendChild(grip);
                }

                const meta = document.createElement("div");
                meta.className = "workspace-customize-meta";

                const name = document.createElement("span");
                name.className = "workspace-customize-name";
                name.textContent = label;
                meta.appendChild(name);

                if (secLabel && activeTab === "overview" && hasTabs) {
                    const sub = document.createElement("span");
                    sub.className = "workspace-drawer-sub";
                    sub.textContent = secLabel;
                    meta.appendChild(sub);
                }
                row.appendChild(meta);

                const controls = document.createElement("div");
                controls.className = "workspace-drawer-controls";

                if (widgets.length > 1) {
                    const moveWrap = document.createElement("div");
                    moveWrap.className = "workspace-drawer-move";

                    const upBtn = document.createElement("button");
                    upBtn.type = "button";
                    upBtn.className = "workspace-move-btn";
                    upBtn.dataset.customizeMove = "up";
                    upBtn.dataset.customizeId = id;
                    upBtn.dataset.customizeKind = kind;
                    upBtn.disabled = idx === 0;
                    upBtn.setAttribute("aria-label", `${upLabel}: ${label}`);
                    upBtn.textContent = "↑";

                    const downBtn = document.createElement("button");
                    downBtn.type = "button";
                    downBtn.className = "workspace-move-btn";
                    downBtn.dataset.customizeMove = "down";
                    downBtn.dataset.customizeId = id;
                    downBtn.dataset.customizeKind = kind;
                    downBtn.disabled = idx === widgets.length - 1;
                    downBtn.setAttribute("aria-label", `${downLabel}: ${label}`);
                    downBtn.textContent = "↓";

                    moveWrap.append(upBtn, downBtn);
                    controls.appendChild(moveWrap);
                }

                const sw = document.createElement("button");
                sw.type = "button";
                sw.className = "workspace-switch" + (isOn ? " is-on" : "");
                sw.setAttribute("role", "switch");
                sw.setAttribute("aria-checked", String(isOn));
                sw.setAttribute("aria-label", label);
                sw.dataset.customizeSwitch = id;
                controls.appendChild(sw);

                row.appendChild(controls);
                list.appendChild(row);
            });
        }

        const emptyEl = panel.querySelector("[data-customize-empty]");
        if (emptyEl) emptyEl.hidden = totalRendered > 0;
    };

    const setDrawerOpen = (root, open) => {
        const panel = getDrawer();
        const backdrop = getBackdrop();
        const toggleBtn = root?.querySelector("[data-workspace-customize-toggle]");
        if (!panel) return;
        panel.hidden = !open;
        if (backdrop) backdrop.hidden = !open;
        if (toggleBtn) toggleBtn.setAttribute("aria-expanded", String(open));
        document.body.classList.toggle("workspace-drawer-open", open);
        if (open) {
            drawerTab = root.dataset.activeSection || "overview";
            drawerQuery = "";
            const searchInput = panel.querySelector("[data-customize-search]");
            if (searchInput) searchInput.value = "";
            renderCustomizeDrawer();
        }
    };

    const reorderKind = (root, kind, updater) => {
        const currentIds = getKindWidgets(root, kind).map(el => el.dataset.widgetId);
        if (currentIds.length === 0) return;
        const nextIds = updater(currentIds);
        if (!nextIds) return;
        const prefs = loadPrefs(root);
        prefs.order = prefs.order || {};
        prefs.order[kind] = nextIds;
        savePrefs(root, prefs);
        applyOrder(root, prefs);
        applyWorkspaceView(root.dataset.activeSection || "overview", prefs);
        renderCustomizeDrawer();
    };

    const toggleCardForTab = (root, id, desiredOn, tabOverride) => {
        const widget = root.querySelector(`[data-widget-container] > [data-widget-id="${CSS.escape(id)}"]`);
        if (!widget) return;
        const hasTabs = root.querySelectorAll("[data-workspace-tabs] [data-workspace-tab]").length > 1;
        const tab = tabOverride || (hasTabs ? drawerTab : "overview");
        const prefs = loadPrefs(root);
        const hidden = new Set(prefs.hidden);
        const pinned = new Set(prefs.overviewPinned);
        const unpinned = new Set(prefs.overviewUnpinned);

        if (hasTabs && tab === "overview") {
            if (desiredOn) {
                hidden.delete(id);
                unpinned.delete(id);
                pinned.add(id);
            } else {
                pinned.delete(id);
                unpinned.add(id);
            }
        } else {
            if (desiredOn) hidden.delete(id);
            else hidden.add(id);
        }

        prefs.hidden = [...hidden];
        prefs.overviewPinned = [...pinned];
        prefs.overviewUnpinned = [...unpinned];
        savePrefs(root, prefs);
        applyWorkspaceView(root.dataset.activeSection || "overview", prefs);
        renderCustomizeDrawer();
    };

    // Lightweight floating tooltip for inline SVG charts
    let tooltipEl = null;
    const ensureTooltip = () => {
        if (tooltipEl && tooltipEl.isConnected) return tooltipEl;
        tooltipEl = document.createElement("div");
        tooltipEl.className = "workspace-chart-tooltip";
        tooltipEl.setAttribute("role", "tooltip");
        tooltipEl.hidden = true;
        document.body.appendChild(tooltipEl);
        return tooltipEl;
    };
    const hideTooltip = () => {
        if (tooltipEl) tooltipEl.hidden = true;
    };
    document.addEventListener("mouseover", event => {
        const tipTarget = event.target.closest("[data-workspace-dashboard] [data-chart-tip]");
        if (!tipTarget) return;
        const text = tipTarget.dataset.chartTip;
        if (!text) return;
        const tip = ensureTooltip();
        tip.textContent = text;
        tip.hidden = false;
    });
    document.addEventListener("mousemove", event => {
        if (!tooltipEl || tooltipEl.hidden) return;
        const tipTarget = event.target.closest("[data-workspace-dashboard] [data-chart-tip]");
        if (!tipTarget) {
            hideTooltip();
            return;
        }
        const x = Math.min(window.innerWidth - tooltipEl.offsetWidth - 12, event.clientX + 12);
        const y = Math.max(8, event.clientY - tooltipEl.offsetHeight - 10);
        tooltipEl.style.left = `${Math.max(8, x)}px`;
        tooltipEl.style.top = `${y}px`;
    });
    document.addEventListener("mouseout", event => {
        const tipTarget = event.target.closest("[data-workspace-dashboard] [data-chart-tip]");
        if (tipTarget && !tipTarget.contains(event.relatedTarget)) hideTooltip();
    });

    const calendarStates = new WeakMap();

    const parseIsoDate = iso => {
        const parts = String(iso || "").split("-").map(Number);
        if (parts.length !== 3 || parts.some(Number.isNaN)) return null;
        return { year: parts[0], month: parts[1], day: parts[2] };
    };
    const toIsoDate = (year, month, day) =>
        `${year}-${String(month).padStart(2, "0")}-${String(day).padStart(2, "0")}`;
    const formatHours = hours => {
        const num = Number(hours);
        if (!Number.isFinite(num) || num <= 0) return "";
        return `${Number.isInteger(num) ? num : Number(num.toFixed(2))}h`;
    };
    const getHolidaysForDate = (payload, year, month, day) => {
        const iso = toIsoDate(year, month, day);
        const matches = [];
        const seen = new Set();
        for (const h of payload.holidays || []) {
            let hit = false;
            if (h.isRecurring) {
                const parsed = parseIsoDate(h.date);
                hit = Boolean(parsed && parsed.month === month && parsed.day === day);
            } else {
                hit = h.date === iso;
            }
            if (hit) {
                const key = `${h.name}|${h.scopeLabel || ""}`;
                if (!seen.has(key)) {
                    seen.add(key);
                    matches.push(h);
                }
            }
        }
        return matches;
    };
    const getLeavesForDate = (payload, iso) =>
        (payload.approvedLeaves || []).filter(lv => lv.fromDate <= iso && iso <= lv.toDate);
    const getInterviewsForDate = (payload, iso) =>
        (payload.bookedInterviews || []).filter(iv => iv.date === iso);

    const classifyCalendarDay = (state, year, month, day) => {
        const { payload, patternByDow, labels } = state;
        const dt = new Date(year, month - 1, day);
        const dow = dt.getDay();
        const iso = toIsoDate(year, month, day);
        const pat = patternByDow.get(dow);
        const isWorkingWeekday = pat ? Boolean(pat.isWorkingDay) : (dow !== 0 && dow !== 6);
        const holidays = getHolidaysForDate(payload, year, month, day);
        const hasHoliday = holidays.length > 0;
        const isHolidayOff = hasHoliday && payload.observePublicHolidays;
        const isHolidayWorking = hasHoliday && !payload.observePublicHolidays && isWorkingWeekday;
        const leaves = getLeavesForDate(payload, iso);
        const isLeave = leaves.length > 0 && isWorkingWeekday && !isHolidayOff;
        const interviews = getInterviewsForDate(payload, iso);
        const hasInterviews = interviews.length > 0;

        let tone = "working";
        let statusLabel = labels.working;
        if (isHolidayOff) {
            tone = "holiday";
            statusLabel = labels.holiday;
        } else if (isLeave) {
            tone = "leave";
            statusLabel = labels.leave;
        } else if (isHolidayWorking) {
            tone = "holiday-work";
            statusLabel = labels.holidayWorking;
        } else if (!isWorkingWeekday) {
            tone = "rest";
            statusLabel = labels.rest;
        }

        return {
            iso,
            dt,
            pat,
            isWorkingWeekday,
            holidays,
            leaves,
            interviews,
            hasInterviews,
            isHolidayOff,
            isHolidayWorking,
            isLeave,
            tone,
            statusLabel
        };
    };

    const renderCalendar = el => {
        const state = calendarStates.get(el);
        if (!state) return;
        const { payload, labels, viewYear, viewMonth, selectedIso } = state;
        const lang = document.documentElement.lang || undefined;

        const titleEl = el.querySelector("[data-cal-title]");
        if (titleEl) {
            const monthDate = new Date(viewYear, viewMonth - 1, 1);
            titleEl.textContent = new Intl.DateTimeFormat(lang, { month: "long", year: "numeric" }).format(monthDate);
        }

        const gridEl = el.querySelector("[data-cal-grid]");
        if (gridEl) {
            gridEl.replaceChildren();
            const firstDow = new Date(viewYear, viewMonth - 1, 1).getDay();
            const startOffset = (firstDow + 6) % 7;
            const daysInMonth = new Date(viewYear, viewMonth, 0).getDate();
            const totalCells = Math.ceil((startOffset + daysInMonth) / 7) * 7;
            const dateFmt = new Intl.DateTimeFormat(lang, { weekday: "short", day: "numeric", month: "short", year: "numeric" });

            for (let i = 0; i < totalCells; i++) {
                const cellDate = new Date(viewYear, viewMonth - 1, 1 - startOffset + i);
                const cy = cellDate.getFullYear();
                const cm = cellDate.getMonth() + 1;
                const cd = cellDate.getDate();
                const isOutside = cm !== viewMonth || cy !== viewYear;
                const info = classifyCalendarDay(state, cy, cm, cd);
                const isToday = info.iso === payload.today;
                const isSelected = info.iso === selectedIso;

                const btn = document.createElement("button");
                btn.type = "button";
                btn.className = "workspace-cal-day";
                btn.dataset.calDay = info.iso;
                btn.dataset.calTone = info.tone;
                if (isOutside) btn.classList.add("is-outside");
                if (isToday) btn.classList.add("is-today");
                if (isSelected) btn.classList.add("is-selected");
                btn.setAttribute("aria-pressed", String(isSelected));

                const ariaParts = [dateFmt.format(cellDate), info.statusLabel];
                if (info.holidays.length > 0) ariaParts.push(info.holidays.map(h => h.name).join(", "));
                if (info.isLeave) ariaParts.push(info.leaves.map(l => l.leaveType).join(", "));
                if (info.hasInterviews) {
                    const cnt = info.interviews.length;
                    ariaParts.push(cnt === 1 ? `1 ${labels.interview}` : `${cnt} ${labels.interviews}`);
                }
                btn.setAttribute("aria-label", ariaParts.join(" · "));
                btn.title = ariaParts.join(" · ");

                const num = document.createElement("span");
                num.className = "workspace-cal-num";
                num.textContent = String(cd);
                btn.appendChild(num);

                if (info.holidays.length > 0 || info.isLeave || info.hasInterviews) {
                    const dots = document.createElement("span");
                    dots.className = "workspace-cal-dots";
                    dots.setAttribute("aria-hidden", "true");
                    if (info.holidays.length > 0) {
                        const d = document.createElement("i");
                        d.className = info.isHolidayOff ? "is-holiday" : "is-holiday-work";
                        dots.appendChild(d);
                    }
                    if (info.isLeave) {
                        const d = document.createElement("i");
                        d.className = "is-leave";
                        dots.appendChild(d);
                    }
                    if (info.hasInterviews) {
                        const d = document.createElement("i");
                        d.className = "is-interview";
                        dots.appendChild(d);
                    }
                    btn.appendChild(dots);
                }

                gridEl.appendChild(btn);
            }
        }

        const detailEl = el.querySelector("[data-cal-detail]");
        if (detailEl) {
            detailEl.replaceChildren();
            const parsedSel = parseIsoDate(selectedIso) || parseIsoDate(payload.today);
            if (parsedSel) {
                const info = classifyCalendarDay(state, parsedSel.year, parsedSel.month, parsedSel.day);
                const dateLabel = new Intl.DateTimeFormat(lang, { weekday: "short", day: "numeric", month: "short", year: "numeric" }).format(info.dt);

                const top = document.createElement("div");
                top.className = "workspace-cal-detail-top";

                const dateStrong = document.createElement("strong");
                dateStrong.textContent = dateLabel;
                top.appendChild(dateStrong);

                const badge = document.createElement("span");
                badge.className = "workspace-cal-badge";
                badge.dataset.calTone = info.tone;
                badge.textContent = info.statusLabel;
                top.appendChild(badge);
                detailEl.appendChild(top);

                const notes = [];
                if (info.holidays.length > 0) {
                    notes.push(info.holidays.map(h => h.scopeLabel ? `${h.name} (${h.scopeLabel})` : h.name).join(" · "));
                }
                if (info.isLeave) {
                    notes.push(info.leaves.map(l => l.leaveType).join(", "));
                }
                if ((info.tone === "working" || info.tone === "holiday-work") && info.pat) {
                    const parts = [];
                    if (info.pat.shiftTime) parts.push(info.pat.shiftTime);
                    const hrs = formatHours(info.pat.hours);
                    if (hrs) parts.push(hrs);
                    if (parts.length > 0) notes.push(parts.join(" · "));
                }

                if (notes.length > 0) {
                    const sub = document.createElement("small");
                    sub.className = "workspace-cal-detail-sub";
                    sub.textContent = notes.join(" — ");
                    detailEl.appendChild(sub);
                }

                if (info.hasInterviews) {
                    const list = document.createElement("div");
                    list.className = "workspace-cal-detail-interviews";
                    for (const iv of info.interviews) {
                        const row = document.createElement("div");
                        row.className = "workspace-cal-interview-item";

                        const timeEl = document.createElement("b");
                        timeEl.textContent = `${iv.startTime}–${iv.endTime}`;

                        const metaParts = [iv.title || labels.interview];
                        if (iv.roundNo > 0) metaParts.push(`${labels.round} ${iv.roundNo}`);
                        if (iv.mode) metaParts.push(iv.mode);
                        const metaEl = document.createElement("span");
                        metaEl.textContent = metaParts.join(" · ");

                        row.append(timeEl, metaEl);
                        list.appendChild(row);
                    }
                    if (payload.interviewsUrl) {
                        const link = document.createElement("a");
                        link.className = "workspace-cal-interview-link";
                        try {
                            const url = new URL(payload.interviewsUrl, window.location.origin);
                            url.searchParams.set("CalYear", String(parsedSel.year));
                            url.searchParams.set("CalMonth", String(parsedSel.month));
                            url.searchParams.set("SelectedCalDate", info.iso);
                            link.href = url.pathname + url.search;
                        } catch {
                            link.href = payload.interviewsUrl;
                        }
                        link.textContent = `${labels.openInterviews} →`;
                        list.appendChild(link);
                    }
                    detailEl.appendChild(list);
                }
            }
        }

        const holidaysEl = el.querySelector("[data-cal-holidays]");
        if (holidaysEl) {
            holidaysEl.replaceChildren();
            const daysInMonth = new Date(viewYear, viewMonth, 0).getDate();
            const shortFmt = new Intl.DateTimeFormat(lang, { day: "numeric", month: "short" });
            const monthItems = [];
            for (let d = 1; d <= daysInMonth; d++) {
                const hs = getHolidaysForDate(payload, viewYear, viewMonth, d);
                for (const h of hs) {
                    monthItems.push({
                        iso: toIsoDate(viewYear, viewMonth, d),
                        shortDate: shortFmt.format(new Date(viewYear, viewMonth - 1, d)),
                        name: h.name,
                        scope: h.scopeLabel
                    });
                }
            }
            if (monthItems.length === 0) {
                const empty = document.createElement("span");
                empty.className = "workspace-cal-no-holidays";
                empty.textContent = labels.noHolidays;
                holidaysEl.appendChild(empty);
            } else {
                for (const item of monthItems) {
                    const chip = document.createElement("button");
                    chip.type = "button";
                    chip.className = "workspace-cal-holiday-chip" + (item.iso === selectedIso ? " is-selected" : "");
                    chip.dataset.calDay = item.iso;

                    const dtSpan = document.createElement("b");
                    dtSpan.textContent = item.shortDate;
                    const nmSpan = document.createElement("span");
                    nmSpan.textContent = item.scope ? `${item.name} (${item.scope})` : item.name;
                    chip.append(dtSpan, nmSpan);
                    holidaysEl.appendChild(chip);
                }
            }
        }

        const interviewsEl = el.querySelector("[data-cal-interviews]");
        if (interviewsEl) {
            interviewsEl.replaceChildren();
            const monthPrefix = `${viewYear}-${String(viewMonth).padStart(2, "0")}-`;
            const shortFmt = new Intl.DateTimeFormat(lang, { day: "numeric", month: "short" });
            const monthInterviews = (payload.bookedInterviews || []).filter(iv => (iv.date || "").startsWith(monthPrefix));
            if (monthInterviews.length === 0) {
                const empty = document.createElement("span");
                empty.className = "workspace-cal-no-holidays";
                empty.textContent = labels.noInterviews;
                interviewsEl.appendChild(empty);
            } else {
                for (const iv of monthInterviews) {
                    const parsed = parseIsoDate(iv.date);
                    const shortDate = parsed ? shortFmt.format(new Date(parsed.year, parsed.month - 1, parsed.day)) : iv.date;
                    const chip = document.createElement("button");
                    chip.type = "button";
                    chip.className = "workspace-cal-interview-chip" + (iv.date === selectedIso ? " is-selected" : "");
                    chip.dataset.calDay = iv.date;

                    const dtSpan = document.createElement("b");
                    dtSpan.textContent = `${shortDate} · ${iv.startTime}`;
                    const nmSpan = document.createElement("span");
                    nmSpan.textContent = iv.roundNo > 0 ? `${iv.title} (R${iv.roundNo})` : iv.title;
                    chip.append(dtSpan, nmSpan);
                    interviewsEl.appendChild(chip);
                }
            }
        }
    };

    const initCalendars = root => {
        root.querySelectorAll("[data-workspace-calendar]").forEach(el => {
            const raw = el.dataset.calendarJson;
            if (!raw) return;
            let payload;
            try {
                payload = JSON.parse(raw);
            } catch {
                return;
            }
            const todayParts = parseIsoDate(payload.today) || (() => {
                const now = new Date();
                return { year: now.getFullYear(), month: now.getMonth() + 1, day: now.getDate() };
            })();
            const patternByDow = new Map();
            for (const p of payload.weekPattern || []) {
                patternByDow.set(Number(p.dayOfWeek), p);
            }
            calendarStates.set(el, {
                payload,
                patternByDow,
                viewYear: todayParts.year,
                viewMonth: todayParts.month,
                selectedIso: toIsoDate(todayParts.year, todayParts.month, todayParts.day),
                labels: {
                    working: el.dataset.labelWorking || "Working day",
                    rest: el.dataset.labelRest || "Rest day",
                    holiday: el.dataset.labelHoliday || "Holiday (day off)",
                    holidayWorking: el.dataset.labelHolidayWorking || "Public holiday (working shift)",
                    leave: el.dataset.labelLeave || "Approved leave",
                    interview: el.dataset.labelInterview || "Booked interview",
                    interviews: el.dataset.labelInterviews || "Booked interviews",
                    round: el.dataset.labelRound || "Round",
                    openInterviews: el.dataset.labelOpenInterviews || "Open My Interviews",
                    noHolidays: el.dataset.labelNoHolidays || "No public holidays this month",
                    noInterviews: el.dataset.labelNoInterviews || "No booked interviews this month",
                    today: el.dataset.labelToday || "Today"
                }
            });
            renderCalendar(el);
        });
    };

    let heroCarouselTimer = null;
    const initHeroCarousel = () => {
        if (heroCarouselTimer) {
            clearInterval(heroCarouselTimer);
            heroCarouselTimer = null;
        }
        const carousel = document.querySelector("[data-hero-carousel]");
        if (!carousel) return;
        const slides = [...carousel.querySelectorAll("[data-hero-slide]")];
        const dots = [...carousel.querySelectorAll("[data-hero-dot]")];
        if (slides.length <= 1) return;

        let index = 0;
        let paused = false;
        const show = next => {
            index = ((next % slides.length) + slides.length) % slides.length;
            slides.forEach((slide, i) => {
                const active = i === index;
                slide.classList.toggle("is-current", active);
                slide.setAttribute("aria-hidden", String(!active));
            });
            dots.forEach((dot, i) => {
                const active = i === index;
                dot.classList.toggle("is-current", active);
                dot.setAttribute("aria-selected", String(active));
            });
        };

        carousel.querySelector("[data-hero-prev]")?.addEventListener("click", () => show(index - 1));
        carousel.querySelector("[data-hero-next]")?.addEventListener("click", () => show(index + 1));
        dots.forEach(dot => dot.addEventListener("click", () => show(Number(dot.dataset.heroDot) || 0)));
        carousel.addEventListener("mouseenter", () => { paused = true; });
        carousel.addEventListener("mouseleave", () => { paused = false; });
        carousel.addEventListener("focusin", () => { paused = true; });
        carousel.addEventListener("focusout", () => { paused = false; });

        if (!matchMedia("(prefers-reduced-motion: reduce)").matches) {
            heroCarouselTimer = setInterval(() => {
                if (!carousel.isConnected) {
                    clearInterval(heroCarouselTimer);
                    heroCarouselTimer = null;
                    return;
                }
                if (!paused) show(index + 1);
            }, 7000);
        }
    };

    const initWorkspace = () => {
        hideTooltip();
        document.body.classList.remove("workspace-drawer-open");
        initHeroCarousel();
        const root = getRoot();
        if (!root) {
            document.querySelectorAll("[data-workspace-portal='true']").forEach(el => el.remove());
            return;
        }
        portalDrawer(root);
        drawerQuery = "";
        drawerShownOnly = false;
        captureDefaultOrder(root);
        const prefs = loadPrefs(root);
        applyOrder(root, prefs);
        let savedTab = "overview";
        try { savedTab = sessionStorage.getItem(tabStorageKey()) || "overview"; } catch { }
        drawerTab = savedTab;
        applyWorkspaceView(savedTab, prefs);
        observeMasonry(root);
        initCalendars(root);
        animateMetrics();
    };

    masonryMedia.addEventListener("change", () => scheduleMasonry(getRoot()));

    document.addEventListener("click", event => {
        const root = getRoot();
        const tabButton = event.target.closest("[data-workspace-dashboard] [data-workspace-tab]");
        if (tabButton) {
            const section = tabButton.dataset.workspaceTab || "overview";
            drawerTab = section;
            applyWorkspaceView(section);
            try { sessionStorage.setItem(tabStorageKey(), section); } catch { }
            return;
        }
        const drawerTabBtn = event.target.closest("[data-workspace-customize-panel] [data-drawer-tab]");
        if (drawerTabBtn && root) {
            drawerTab = drawerTabBtn.dataset.drawerTab || "overview";
            applyWorkspaceView(drawerTab);
            try { sessionStorage.setItem(tabStorageKey(), drawerTab); } catch { }
            renderCustomizeDrawer();
            return;
        }
        const shownOnlyBtn = event.target.closest("[data-workspace-customize-panel] [data-customize-shown-only]");
        if (shownOnlyBtn && root) {
            drawerShownOnly = !drawerShownOnly;
            renderCustomizeDrawer();
            return;
        }
        const switchBtn = event.target.closest("[data-workspace-customize-panel] [data-customize-switch]");
        if (switchBtn && root) {
            const id = switchBtn.dataset.customizeSwitch;
            const currentlyOn = switchBtn.getAttribute("aria-checked") === "true";
            toggleCardForTab(root, id, !currentlyOn);
            return;
        }
        const bulkBtn = event.target.closest("[data-workspace-customize-panel] [data-customize-bulk]");
        if (bulkBtn && root) {
            const { customizeBulk: action, customizeKind: kind } = bulkBtn.dataset;
            const hasTabs = root.querySelectorAll("[data-workspace-tabs] [data-workspace-tab]").length > 1;
            const activeTab = hasTabs ? drawerTab : "overview";
            const prefs = loadPrefs(root);
            const targets = getMatchingWidgets(root, kind, activeTab, hasTabs, prefs, drawerQuery, false)
                .map(w => w.dataset.widgetId);
            const hidden = new Set(prefs.hidden);
            const pinned = new Set(prefs.overviewPinned);
            const unpinned = new Set(prefs.overviewUnpinned);
            const show = action === "show";
            for (const id of targets) {
                if (hasTabs && activeTab === "overview") {
                    if (show) {
                        hidden.delete(id);
                        unpinned.delete(id);
                        pinned.add(id);
                    } else {
                        pinned.delete(id);
                        unpinned.add(id);
                    }
                } else {
                    if (show) hidden.delete(id);
                    else hidden.add(id);
                }
            }
            prefs.hidden = [...hidden];
            prefs.overviewPinned = [...pinned];
            prefs.overviewUnpinned = [...unpinned];
            savePrefs(root, prefs);
            applyWorkspaceView(root.dataset.activeSection || "overview", prefs);
            renderCustomizeDrawer();
            return;
        }
        const toggleCustomize = event.target.closest("[data-workspace-dashboard] [data-workspace-customize-toggle]");
        if (toggleCustomize && root) {
            const panel = getDrawer();
            setDrawerOpen(root, Boolean(panel?.hidden));
            return;
        }
        const closeCustomize = event.target.closest("[data-workspace-customize-close], [data-workspace-customize-backdrop]");
        if (closeCustomize && root) {
            setDrawerOpen(root, false);
            return;
        }
        const resetCustomize = event.target.closest("[data-workspace-customize-reset]");
        if (resetCustomize && root) {
            try { localStorage.removeItem(getPrefsKey(root)); } catch { }
            const fresh = emptyPrefs();
            applyOrder(root, fresh);
            applyWorkspaceView(root.dataset.activeSection || "overview", fresh);
            renderCustomizeDrawer();
            return;
        }
        const moveBtn = event.target.closest("[data-workspace-customize-panel] [data-customize-move]");
        if (moveBtn && root) {
            const { customizeKind: kind, customizeId: id, customizeMove: dir } = moveBtn.dataset;
            const hasTabs = root.querySelectorAll("[data-workspace-tabs] [data-workspace-tab]").length > 1;
            const activeTab = hasTabs ? drawerTab : "overview";
            const prefs = loadPrefs(root);
            const visibleIds = getMatchingWidgets(root, kind, activeTab, hasTabs, prefs, drawerQuery, drawerShownOnly)
                .map(w => w.dataset.widgetId);
            const visIdx = visibleIds.indexOf(id);
            const neighborIdx = dir === "up" ? visIdx - 1 : visIdx + 1;
            if (visIdx < 0 || neighborIdx < 0 || neighborIdx >= visibleIds.length) return;
            const neighborId = visibleIds[neighborIdx];
            reorderKind(root, kind, ids => {
                const a = ids.indexOf(id);
                const b = ids.indexOf(neighborId);
                if (a < 0 || b < 0) return null;
                const copy = [...ids];
                [copy[a], copy[b]] = [copy[b], copy[a]];
                return copy;
            });
            return;
        }
        const calNavBtn = event.target.closest("[data-workspace-calendar] [data-cal-nav]");
        if (calNavBtn) {
            const calEl = calNavBtn.closest("[data-workspace-calendar]");
            const state = calEl ? calendarStates.get(calEl) : null;
            if (!state) return;
            const delta = Number(calNavBtn.dataset.calNav) || 0;
            const next = new Date(state.viewYear, state.viewMonth - 1 + delta, 1);
            state.viewYear = next.getFullYear();
            state.viewMonth = next.getMonth() + 1;
            const todayParts = parseIsoDate(state.payload.today);
            state.selectedIso = todayParts && todayParts.year === state.viewYear && todayParts.month === state.viewMonth
                ? state.payload.today
                : toIsoDate(state.viewYear, state.viewMonth, 1);
            renderCalendar(calEl);
            return;
        }
        const calTodayBtn = event.target.closest("[data-workspace-calendar] [data-cal-today]");
        if (calTodayBtn) {
            const calEl = calTodayBtn.closest("[data-workspace-calendar]");
            const state = calEl ? calendarStates.get(calEl) : null;
            if (!state) return;
            const todayParts = parseIsoDate(state.payload.today);
            if (!todayParts) return;
            state.viewYear = todayParts.year;
            state.viewMonth = todayParts.month;
            state.selectedIso = state.payload.today;
            renderCalendar(calEl);
            return;
        }
        const calDayBtn = event.target.closest("[data-workspace-calendar] [data-cal-day]");
        if (calDayBtn) {
            const calEl = calDayBtn.closest("[data-workspace-calendar]");
            const state = calEl ? calendarStates.get(calEl) : null;
            const parsed = parseIsoDate(calDayBtn.dataset.calDay);
            if (!state || !parsed) return;
            state.viewYear = parsed.year;
            state.viewMonth = parsed.month;
            state.selectedIso = calDayBtn.dataset.calDay;
            renderCalendar(calEl);
            return;
        }
        const button = event.target.closest("[data-workspace-dashboard] [data-pay-amount]");
        if (!button) return;
        const reveal = button.getAttribute("aria-pressed") !== "true";
        const original = button.dataset.revealLabel ?? button.textContent;
        button.dataset.revealLabel = original;
        button.closest(".workspace-stat").querySelector("[data-pay-mask]").textContent = reveal ? button.dataset.payAmount : "••••••";
        button.textContent = reveal ? button.dataset.hideLabel : original;
        button.setAttribute("aria-pressed", String(reveal));
    });

    document.addEventListener("input", event => {
        const search = event.target.closest("[data-workspace-customize-panel] [data-customize-search]");
        if (!search) return;
        drawerQuery = search.value || "";
        renderCustomizeDrawer();
    });

    document.addEventListener("dragstart", event => {
        const item = event.target.closest(".workspace-drawer-item[data-customize-id]");
        if (!item) return;
        dragState = { id: item.dataset.customizeId, kind: item.dataset.customizeKind };
        item.classList.add("is-dragging");
        if (event.dataTransfer) {
            event.dataTransfer.effectAllowed = "move";
            event.dataTransfer.setData("text/plain", dragState.id);
        }
    });
    document.addEventListener("dragover", event => {
        if (!dragState) return;
        const target = event.target.closest(".workspace-drawer-item[data-customize-id]");
        if (!target || target.dataset.customizeKind !== dragState.kind || target.dataset.customizeId === dragState.id) return;
        event.preventDefault();
        document.querySelectorAll(".workspace-drawer-item.is-drag-over").forEach(el => {
            if (el !== target) el.classList.remove("is-drag-over");
        });
        target.classList.add("is-drag-over");
    });
    document.addEventListener("dragleave", event => {
        const target = event.target.closest(".workspace-drawer-item.is-drag-over");
        if (target && !target.contains(event.relatedTarget)) target.classList.remove("is-drag-over");
    });
    document.addEventListener("drop", event => {
        if (!dragState) return;
        const target = event.target.closest(".workspace-drawer-item[data-customize-id]");
        if (!target || target.dataset.customizeKind !== dragState.kind) return;
        event.preventDefault();
        const root = getRoot();
        const srcId = dragState.id;
        const targetId = target.dataset.customizeId;
        const kind = dragState.kind;
        dragState = null;
        document.querySelectorAll(".workspace-drawer-item.is-dragging, .workspace-drawer-item.is-drag-over")
            .forEach(el => el.classList.remove("is-dragging", "is-drag-over"));
        if (!root || srcId === targetId) return;
        reorderKind(root, kind, ids => {
            const from = ids.indexOf(srcId);
            const to = ids.indexOf(targetId);
            if (from < 0 || to < 0) return null;
            const copy = [...ids];
            const [moved] = copy.splice(from, 1);
            copy.splice(to, 0, moved);
            return copy;
        });
    });
    document.addEventListener("dragend", () => {
        dragState = null;
        document.querySelectorAll(".workspace-drawer-item.is-dragging, .workspace-drawer-item.is-drag-over")
            .forEach(el => el.classList.remove("is-dragging", "is-drag-over"));
    });
    document.addEventListener("keydown", event => {
        if (event.key !== "Escape") return;
        const root = getRoot();
        const panel = getDrawer();
        if (!panel || panel.hidden) return;
        setDrawerOpen(root, false);
    });
    initWorkspace();
    document.addEventListener("hrms:page-ready", initWorkspace);
})();
