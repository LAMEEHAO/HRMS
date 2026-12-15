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
    const WIDGET_KINDS = ["attention", "metric", "panel"];
    let dragState = null;
    let customizeFilter = "all";

    const getRoot = () => document.querySelector("[data-workspace-dashboard]");
    const getPrefsKey = root => root?.dataset.workspaceStorageKey || `hrms:dashboard-prefs:v1:${location.pathname}`;
    const loadPrefs = root => {
        try {
            const raw = localStorage.getItem(getPrefsKey(root));
            if (!raw) return { hidden: [], order: {} };
            const parsed = JSON.parse(raw);
            return {
                hidden: Array.isArray(parsed?.hidden) ? parsed.hidden.filter(x => typeof x === "string") : [],
                order: parsed?.order && typeof parsed.order === "object" ? parsed.order : {}
            };
        } catch {
            return { hidden: [], order: {} };
        }
    };
    const savePrefs = (root, prefs) => {
        try {
            localStorage.setItem(getPrefsKey(root), JSON.stringify(prefs));
        } catch { }
    };
    const captureDefaultOrder = root => {
        for (const kind of WIDGET_KINDS) {
            const container = root.querySelector(`[data-widget-container="${kind}"]`);
            if (!container) continue;
            [...container.querySelectorAll(":scope > [data-widget-id]")].forEach((el, index) => {
                if (!el.dataset.defaultIndex) el.dataset.defaultIndex = String(index);
            });
        }
    };
    const applyOrder = (root, prefs) => {
        for (const kind of WIDGET_KINDS) {
            const container = root.querySelector(`[data-widget-container="${kind}"]`);
            if (!container) continue;
            const children = [...container.querySelectorAll(":scope > [data-widget-id]")];
            if (children.length < 2) continue;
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
    const applyWorkspaceView = (section, prefsOverride) => {
        const root = getRoot();
        if (!root) return;
        const prefs = prefsOverride || loadPrefs(root);
        const hiddenSet = new Set(prefs.hidden);
        const tabs = [...root.querySelectorAll("[data-workspace-tabs] [data-workspace-tab]")];
        const allowed = new Set(tabs.map(tab => tab.dataset.workspaceTab));
        const active = tabs.length > 0 && allowed.has(section) ? section : "overview";
        root.dataset.activeSection = active;
        for (const tab of tabs) {
            const selected = tab.dataset.workspaceTab === active;
            tab.classList.toggle("is-active", selected);
            tab.setAttribute("aria-pressed", String(selected));
        }

        let anyInActiveTab = false;
        let anyVisibleInTab = false;
        const sectionVisibleCounts = new Map();
        root.querySelectorAll("[data-workspace-section]").forEach(el => {
            const sec = el.dataset.workspaceSection || "overview";
            const widgetId = el.dataset.widgetId;
            const tabMatches = active === "overview" || sec === active;
            if (tabMatches) anyInActiveTab = true;
            const userHidden = Boolean(widgetId && hiddenSet.has(widgetId));
            const visible = tabMatches && !userHidden;
            el.hidden = !visible;
            el.dataset.workspaceHidden = visible ? "false" : "true";
            if (visible) anyVisibleInTab = true;
            if (!userHidden) sectionVisibleCounts.set(sec, (sectionVisibleCounts.get(sec) || 0) + 1);
        });

        root.querySelectorAll("[data-workspace-group]").forEach(group => {
            const hasVisible = [...group.querySelectorAll(":scope > [data-workspace-section]")].some(el => !el.hidden);
            group.hidden = !hasVisible;
            group.dataset.workspaceHidden = hasVisible ? "false" : "true";
        });

        for (const tab of tabs) {
            const key = tab.dataset.workspaceTab;
            if (!key || key === "overview") continue;
            const badge = tab.querySelector(".workspace-tab-count");
            if (badge) badge.textContent = String(sectionVisibleCounts.get(key) || 0);
        }

        const allHiddenEl = root.querySelector("[data-workspace-all-hidden]");
        if (allHiddenEl) allHiddenEl.hidden = !(anyInActiveTab && !anyVisibleInTab);

        const panel = root.querySelector("[data-workspace-customize-panel]");
        const hiddenBadge = root.querySelector("[data-workspace-hidden-count]");
        if (hiddenBadge) {
            const permittedIds = new Set([...root.querySelectorAll("[data-widget-container] > [data-widget-id]")].map(el => el.dataset.widgetId));
            const count = [...hiddenSet].filter(id => permittedIds.has(id)).length;
            const suffix = panel?.dataset.labelHiddenSuffix || "hidden";
            hiddenBadge.textContent = count > 0 ? `${count} ${suffix}` : "";
            hiddenBadge.hidden = count === 0;
        }
    };
    const renderCustomizePanel = () => {
        const root = getRoot();
        if (!root) return;
        const panel = root.querySelector("[data-workspace-customize-panel]");
        if (!panel) return;
        const prefs = loadPrefs(root);
        const hiddenSet = new Set(prefs.hidden);
        const upLabel = panel.dataset.labelMoveUp || "Move up";
        const downLabel = panel.dataset.labelMoveDown || "Move down";

        panel.querySelectorAll("[data-customize-filter]").forEach(btn => {
            const active = btn.dataset.customizeFilter === customizeFilter;
            btn.classList.toggle("is-active", active);
            btn.setAttribute("aria-pressed", String(active));
        });

        for (const kind of WIDGET_KINDS) {
            const wrap = panel.querySelector(`[data-customize-group-wrap="${kind}"]`);
            const list = panel.querySelector(`[data-customize-list="${kind}"]`);
            const countEl = panel.querySelector(`[data-customize-group-count="${kind}"]`);
            const container = root.querySelector(`[data-widget-container="${kind}"]`);
            if (!wrap || !list) continue;
            const allWidgets = container ? [...container.querySelectorAll(":scope > [data-widget-id]")] : [];
            const widgets = customizeFilter === "all"
                ? allWidgets
                : allWidgets.filter(w => (w.dataset.workspaceSection || "overview") === customizeFilter);
            wrap.hidden = widgets.length === 0;
            if (countEl) {
                const shown = widgets.filter(w => !hiddenSet.has(w.dataset.widgetId)).length;
                countEl.textContent = `${shown}/${widgets.length}`;
            }
            list.replaceChildren();

            widgets.forEach((widget, idx) => {
                const id = widget.dataset.widgetId;
                const label = widget.dataset.widgetLabel || id;
                const secLabel = widget.dataset.widgetSectionLabel || "";
                const isHidden = hiddenSet.has(id);

                const row = document.createElement("div");
                row.className = "workspace-customize-item" + (isHidden ? " is-hidden" : "");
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

                const checkWrap = document.createElement("label");
                checkWrap.className = "workspace-customize-check";

                const input = document.createElement("input");
                input.type = "checkbox";
                input.checked = !isHidden;
                input.dataset.customizeToggle = id;
                checkWrap.appendChild(input);

                const meta = document.createElement("span");
                meta.className = "workspace-customize-meta";

                const text = document.createElement("span");
                text.className = "workspace-customize-name";
                text.textContent = label;
                meta.appendChild(text);

                if (secLabel && customizeFilter === "all") {
                    const chip = document.createElement("span");
                    chip.className = "workspace-customize-section";
                    chip.textContent = secLabel;
                    meta.appendChild(chip);
                }
                checkWrap.appendChild(meta);
                row.appendChild(checkWrap);

                if (widgets.length > 1) {
                    const controls = document.createElement("div");
                    controls.className = "workspace-customize-move";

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

                    controls.append(upBtn, downBtn);
                    row.appendChild(controls);
                }

                list.appendChild(row);
            });
        }
    };
    const reorderKind = (root, kind, updater) => {
        const container = root.querySelector(`[data-widget-container="${kind}"]`);
        if (!container) return;
        const currentIds = [...container.querySelectorAll(":scope > [data-widget-id]")].map(el => el.dataset.widgetId);
        const nextIds = updater(currentIds);
        if (!nextIds) return;
        const prefs = loadPrefs(root);
        prefs.order = prefs.order || {};
        prefs.order[kind] = nextIds;
        savePrefs(root, prefs);
        applyOrder(root, prefs);
        applyWorkspaceView(root.dataset.activeSection || "overview", prefs);
        renderCustomizePanel();
    };
        const initWorkspace = () => {
        const root = getRoot();
        if (!root) return;
        customizeFilter = "all";
        captureDefaultOrder(root);
        const prefs = loadPrefs(root);
        applyOrder(root, prefs);
        let savedTab = "overview";
        try { savedTab = sessionStorage.getItem(tabStorageKey()) || "overview"; } catch { }
        applyWorkspaceView(savedTab, prefs);
        animateMetrics();
    };
    document.addEventListener("click", event => {
        const root = getRoot();
        const tabButton = event.target.closest("[data-workspace-dashboard] [data-workspace-tab]");
        if (tabButton) {
            const section = tabButton.dataset.workspaceTab || "overview";
            applyWorkspaceView(section);
            try { sessionStorage.setItem(tabStorageKey(), section); } catch { }
            return;
        }
        const filterBtn = event.target.closest("[data-workspace-dashboard] [data-customize-filter]");
        if (filterBtn && root) {
            customizeFilter = filterBtn.dataset.customizeFilter || "all";
            renderCustomizePanel();
            return;
        }
        const bulkBtn = event.target.closest("[data-workspace-dashboard] [data-customize-bulk]");
        if (bulkBtn && root) {
            const { customizeBulk: action, customizeKind: kind } = bulkBtn.dataset;
            const container = root.querySelector(`[data-widget-container="${kind}"]`);
            if (!container) return;
            const targets = [...container.querySelectorAll(":scope > [data-widget-id]")]
                .filter(w => customizeFilter === "all" || (w.dataset.workspaceSection || "overview") === customizeFilter)
                .map(w => w.dataset.widgetId);
            const prefs = loadPrefs(root);
            const hiddenSet = new Set(prefs.hidden);
            for (const id of targets) {
                if (action === "show") hiddenSet.delete(id);
                else hiddenSet.add(id);
            }
            prefs.hidden = [...hiddenSet];
            savePrefs(root, prefs);
            applyWorkspaceView(root.dataset.activeSection || "overview", prefs);
            renderCustomizePanel();
            return;
        }
        const toggleCustomize = event.target.closest("[data-workspace-dashboard] [data-workspace-customize-toggle]");
        if (toggleCustomize && root) {
            const panel = root.querySelector("[data-workspace-customize-panel]");
            if (!panel) return;
            const opening = panel.hidden;
            panel.hidden = !opening;
            toggleCustomize.setAttribute("aria-expanded", String(opening));
            if (opening) renderCustomizePanel();
            return;
        }
        const closeCustomize = event.target.closest("[data-workspace-dashboard] [data-workspace-customize-close]");
        if (closeCustomize && root) {
            const panel = root.querySelector("[data-workspace-customize-panel]");
            const btn = root.querySelector("[data-workspace-customize-toggle]");
            if (panel) panel.hidden = true;
            if (btn) btn.setAttribute("aria-expanded", "false");
            return;
        }
        const resetCustomize = event.target.closest("[data-workspace-dashboard] [data-workspace-customize-reset]");
        if (resetCustomize && root) {
            try { localStorage.removeItem(getPrefsKey(root)); } catch { }
            const fresh = { hidden: [], order: {} };
            applyOrder(root, fresh);
            applyWorkspaceView(root.dataset.activeSection || "overview", fresh);
            renderCustomizePanel();
            return;
        }
        const moveBtn = event.target.closest("[data-workspace-dashboard] [data-customize-move]");
        if (moveBtn && root) {
            const { customizeKind: kind, customizeId: id, customizeMove: dir } = moveBtn.dataset;
            const container = root.querySelector(`[data-widget-container="${kind}"]`);
            if (!container) return;
            const visibleIds = [...container.querySelectorAll(":scope > [data-widget-id]")]
                .filter(w => customizeFilter === "all" || (w.dataset.workspaceSection || "overview") === customizeFilter)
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
        const button = event.target.closest("[data-workspace-dashboard] [data-pay-amount]");
        if (!button) return;
        const reveal = button.getAttribute("aria-pressed") !== "true";
        const original = button.dataset.revealLabel ?? button.textContent;
        button.dataset.revealLabel = original;
        button.closest(".workspace-stat").querySelector("[data-pay-mask]").textContent = reveal ? button.dataset.payAmount : "••••••";
        button.textContent = reveal ? button.dataset.hideLabel : original;
        button.setAttribute("aria-pressed", String(reveal));
    });
    document.addEventListener("change", event => {
        const checkbox = event.target.closest("[data-workspace-dashboard] input[data-customize-toggle]");
        if (!checkbox) return;
        const root = getRoot();
        if (!root) return;
        const id = checkbox.dataset.customizeToggle;
        const prefs = loadPrefs(root);
        const hiddenSet = new Set(prefs.hidden);
        if (checkbox.checked) hiddenSet.delete(id);
        else hiddenSet.add(id);
        prefs.hidden = [...hiddenSet];
        savePrefs(root, prefs);
        applyWorkspaceView(root.dataset.activeSection || "overview", prefs);
        checkbox.closest(".workspace-customize-item")?.classList.toggle("is-hidden", !checkbox.checked);
        const kind = checkbox.closest(".workspace-customize-item")?.dataset.customizeKind;
        if (kind) {
            const panel = root.querySelector("[data-workspace-customize-panel]");
            const countEl = panel?.querySelector(`[data-customize-group-count="${kind}"]`);
            const list = panel?.querySelector(`[data-customize-list="${kind}"]`);
            if (countEl && list) {
                const boxes = [...list.querySelectorAll("input[data-customize-toggle]")];
                countEl.textContent = `${boxes.filter(b => b.checked).length}/${boxes.length}`;
            }
        }
    });
    document.addEventListener("dragstart", event => {
        const item = event.target.closest(".workspace-customize-item[data-customize-id]");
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
        const target = event.target.closest(".workspace-customize-item[data-customize-id]");
        if (!target || target.dataset.customizeKind !== dragState.kind || target.dataset.customizeId === dragState.id) return;
        event.preventDefault();
        document.querySelectorAll(".workspace-customize-item.is-drag-over").forEach(el => {
            if (el !== target) el.classList.remove("is-drag-over");
        });
        target.classList.add("is-drag-over");
    });
    document.addEventListener("dragleave", event => {
        const target = event.target.closest(".workspace-customize-item.is-drag-over");
        if (target && !target.contains(event.relatedTarget)) target.classList.remove("is-drag-over");
    });
    document.addEventListener("drop", event => {
        if (!dragState) return;
        const target = event.target.closest(".workspace-customize-item[data-customize-id]");
        if (!target || target.dataset.customizeKind !== dragState.kind) return;
        event.preventDefault();
        const root = getRoot();
        const srcId = dragState.id;
        const targetId = target.dataset.customizeId;
        const kind = dragState.kind;
        dragState = null;
        document.querySelectorAll(".workspace-customize-item.is-dragging, .workspace-customize-item.is-drag-over")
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
        document.querySelectorAll(".workspace-customize-item.is-dragging, .workspace-customize-item.is-drag-over")
            .forEach(el => el.classList.remove("is-dragging", "is-drag-over"));
    });
    document.addEventListener("keydown", event => {
        if (event.key !== "Escape") return;
        const root = getRoot();
        const panel = root?.querySelector("[data-workspace-customize-panel]");
        if (!panel || panel.hidden) return;
        panel.hidden = true;
        root.querySelector("[data-workspace-customize-toggle]")?.setAttribute("aria-expanded", "false");
    });
    initWorkspace();
    document.addEventListener("hrms:page-ready", initWorkspace);
})();
