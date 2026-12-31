(() => {
    if (window.hrmsCorporateKpiRedesign) return;
    const motion = matchMedia("(prefers-reduced-motion: reduce)");
    function restoreDetail(detail, focusTarget) {
        if (!detail?.isConnected) return;
        detail.removeAttribute("data-editor-open");
        if (!detail.open) detail.showModal();
        if (!motion.matches) detail.animate([{ opacity: 0 }, { opacity: 1 }], {
            duration: 160, easing: "ease-out"
        });
        focusTarget?.focus({ preventScroll: true });
    }
    function positionPopupMenu(menu) {
        const trigger = document.querySelector(`[popovertarget="${CSS.escape(menu.id)}"]`);
        if (!trigger) return;
        const anchor = trigger.getBoundingClientRect();
        const width = menu.offsetWidth || 160;
        const height = menu.offsetHeight || 88;
        const left = Math.max(8, Math.min(anchor.right - width, innerWidth - width - 8));
        const top = anchor.bottom + height + 16 <= innerHeight
            ? anchor.bottom + 8
            : Math.max(8, anchor.top - height - 8);
        menu.style.left = `${left}px`;
        menu.style.top = `${top}px`;
    }
    const repositionOpenMenu = () => {
        const menu = document.querySelector(".kpi-popup-menu:popover-open");
        if (menu) positionPopupMenu(menu);
    };
    window.addEventListener("resize", repositionOpenMenu);
    function attach() {
        const page = document.querySelector(".corporate-kpi-page");
        if (!page || page.hasAttribute("data-redesign-ready")) return;
        page.dataset.redesignReady = "";
        let editor = page.querySelector("[data-kpi-editor]");
        const placeholder = page.querySelector("[data-kpi-editor-placeholder]");
        const chips = page.querySelector("[data-kpi-chips]");
        for (const menu of page.querySelectorAll(".kpi-popup-menu[popover]")) {
            menu.addEventListener("beforetoggle", event => {
                if (event.newState === "open") positionPopupMenu(menu);
            });
            menu.addEventListener("toggle", event => {
                if (event.newState === "open") positionPopupMenu(menu);
            });
            menu.closest("dialog")?.addEventListener("animationend", () => {
                if (menu.matches(":popover-open")) positionPopupMenu(menu);
            });
        }
        const closeEditor = () => {
            if (!editor) return;
            editor.close();
        };
        async function openEditor(link) {
            if (editor?.open) return;
            const returnUrl = location.href;
            const detail = link.closest(".kpi-detail-popup");
            const destination = new URL(link.href, location.href);
            const requestUrl = new URL(destination);
            const siteEditor = page.classList.contains("site-kpi-page");
            requestUrl.searchParams.set("handler", siteEditor ? "SiteEditor" : "CorporateEditor");
            const loading = placeholder.content.firstElementChild.cloneNode(true);
            loading.querySelector("h2").textContent = link.dataset.editorTitle || link.textContent.trim();
            const subtitle = loading.querySelector("[data-kpi-loading-subtitle]");
            subtitle.textContent = link.dataset.editorSubtitle || "";
            subtitle.hidden = !subtitle.textContent;
            editor = loading;
            page.append(loading);
            const controller = new AbortController();
            loading.addEventListener("close", () => {
                controller.abort();
                if (!loading.isConnected) return;
                loading.remove();
                window.hrmsSlidingTabs?.scan();
                if (editor === loading) editor = null;
                if (!siteEditor) history.replaceState(history.state, "", returnUrl);
                if (detail) restoreDetail(detail, link);
                else if (link.isConnected) link.focus({ preventScroll: true });
            }, { once: true });
            loading.showModal();
            if (detail?.open) detail.setAttribute("data-editor-open", "");
            loading.querySelector("h2").focus({ preventScroll: true });
            try {
                const response = await fetch(requestUrl, {
                    credentials: "same-origin", cache: "no-store", signal: controller.signal
                });
                if (!response.ok) throw new Error("Editor unavailable");
                const markup = new DOMParser().parseFromString(await response.text(), "text/html");
                const source = markup.querySelector("[data-kpi-editor]");
                if (!source) throw new Error("Editor missing");
                if (!loading.open || !loading.isConnected || controller.signal.aborted) return;
                for (const attribute of source.attributes) {
                    if (attribute.name.startsWith("data-")) loading.setAttribute(attribute.name, attribute.value);
                }
                const closeFocused = document.activeElement.matches("[data-kpi-edit-close]");
                loading.classList.remove("kpi-editor-loading");
                loading.replaceChildren(...Array.from(source.childNodes, node => document.importNode(node, true)));
                if (!siteEditor) history.replaceState(history.state, "", destination.href);
                window.hrmsSlidingTabs?.scan();
                initializeEditor(loading);
                loading.querySelector(closeFocused ? "[data-kpi-edit-close]" : "h2").focus({ preventScroll: true });
                if (!motion.matches) loading.querySelector(".kpi-popup-body").animate(
                    [{ opacity: .65 }, { opacity: 1 }], { duration: 160, easing: "ease-out" }
                );
            } catch {
                if (controller.signal.aborted || !loading.open || !loading.isConnected) return;
                loading.querySelector("[role='status']").hidden = true;
                loading.querySelector(".kpi-editor-skeleton").hidden = true;
                const failure = loading.querySelector("[data-kpi-editor-failure]");
                const fallback = failure.querySelector("a");
                fallback.href = destination.href;
                failure.hidden = false;
                fallback.focus({ preventScroll: true });
            }
        }
        page.addEventListener("click", async event => {
            const editLink = event.target.closest("a[data-kpi-edit-open]");
            if (editLink && placeholder && !event.defaultPrevented && event.button === 0 &&
                !event.metaKey && !event.ctrlKey && !event.shiftKey && !event.altKey) {
                event.preventDefault();
                event.stopPropagation();
                await openEditor(editLink);
                return;
            }
            const filter = event.target.closest("[data-kpi-summary-filter]");
            if (filter) chips?.querySelector(`[data-kpi-filter="${filter.dataset.kpiSummaryFilter}"]`)?.click();
            const tree = event.target.closest("[data-kpi-tree]");
            if (tree) page.querySelectorAll(".corporate-kpi-branch:not([hidden]) .corporate-kpi-cascade")
                .forEach(details => setExpanded(details, tree.dataset.kpiTree === "expand"));
            const expand = event.target.closest(".corporate-kpi-branch .corporate-kpi-cascade > summary");
            if (expand && !event.defaultPrevented) {
                event.preventDefault();
                const details = expand.parentElement;
                setExpanded(details, !(expansions.get(details)?.open ?? details.open));
            }
            const progress = event.target.closest("[data-kpi-progress-open]");
            if (progress) {
                const panel = document.getElementById(progress.dataset.kpiProgressOpen);
                document.getElementById(panel.getAttribute("aria-labelledby"))?.click();
                panel.querySelector('input:not([type=hidden])')?.focus();
            }
            const readings = event.target.closest("[data-kpi-readings-toggle]");
            if (readings) {
                const panel = document.getElementById(readings.getAttribute("aria-controls"));
                panel.hidden = !panel.hidden;
                readings.setAttribute("aria-expanded",String(!panel.hidden));
            }
            const archive = event.target.closest("[data-kpi-archive-open]");
            if (archive) {
                archive.closest("[popover]")?.hidePopover();
                document.getElementById(archive.dataset.kpiArchiveOpen)?.showModal();
            }
            const archiveClose = event.target.closest("[data-kpi-archive-close]");
            if (archiveClose) archiveClose.closest("dialog").close();
            const copy = event.target.closest("[data-kpi-copy]");
            if (copy) {
                try {
                    await navigator.clipboard.writeText(new URL(copy.dataset.kpiCopy, location.href).href);
                    copy.textContent = "Copied";
                } catch {
                    copy.textContent = "Unable to copy link";
                }
            }
            if (event.target.closest("[data-kpi-edit-close]")) {
                if (editor?.dataset.saving === "true" ||
                    editor?.dataset.dirty === "true" && !confirm(t("Discard unsaved KPI changes?"))) return;
                closeEditor();
            }
        });
        const summary = page.querySelector(".corporate-kpi-score-disclosure");
        summary?.addEventListener("toggle", () => window.dispatchEvent(new Event("resize")));
        page.querySelectorAll("dialog").forEach(dialog => {
            new MutationObserver(() => {
                if (dialog.open) dialog.querySelectorAll("[data-sliding-tabs]").forEach(list => window.hrmsSlidingTabs?.measure(list));
            }).observe(dialog, { attributes: true, attributeFilter: ["open"] });
        });
        if (!editor) return;
        initializeEditor(editor);
        if (editor.dataset.siteReturn) {
            editor.addEventListener("close", () => location.assign(editor.dataset.siteReturn), { once: true });
            return;
        }
        editor.addEventListener("close", () => {
            if (!editor.isConnected) return;
            const url = new URL(location.href);
            const id = url.searchParams.get("kpi");
            url.searchParams.delete("edit");
            const detail = id && document.getElementById("corporate-kpi-"+id);
            if (detail) {
                restoreDetail(detail, detail.querySelector("h2"));
                detail.addEventListener("close", () => {
                    const current = new URL(location.href);
                    current.searchParams.delete("kpi");
                    current.searchParams.delete("KpiTab");
                    history.replaceState(history.state,"",current);
                },{once:true});
            } else url.searchParams.delete("kpi");
            history.replaceState(history.state,"",url);
            editor.remove();
            editor = null;
            window.hrmsSlidingTabs?.scan();
        }, { once: true });
    }
    function initializeEditor(editor) {
        const form = editor.querySelector("[data-kpi-edit-form]");
        const fields = [...form.querySelectorAll("fieldset input:not([type='hidden']),fieldset select,fieldset textarea")];
        const value = field => field.type === "checkbox" || field.type === "radio" ? String(field.checked) : field.value;
        const initial = new Map(fields.map(field => [field,value(field)]));
        const field = name => form.elements.namedItem("Input." + name);
        const weights = JSON.parse(editor.dataset.kpiCycleWeights || "{}");
        const dirtyLabel = editor.querySelector("[data-kpi-dirty]");
        const save = editor.querySelector("[data-kpi-save]");
        const siteForm = form.hasAttribute("data-site-editor-form");
        function sync() {
            const changes = fields.filter(field => value(field) !== initial.get(field));
            editor.dataset.dirty = String(changes.length > 0);
            dirtyLabel.hidden = changes.length === 0;
            for (const input of fields) input.closest("label")?.classList.toggle("kpi-edited", changes.includes(input));
            if (siteForm) return;
            editor.querySelector("[data-kpi-unit-suffix]").textContent = field("Unit").value;
            const total = (weights[field("CycleId").value] || 0) + (Number(field("Weight").value) || 0);
            editor.querySelector("[data-kpi-weight-label]").textContent = `Cycle weights total ${Number(total.toFixed(2))}% of 100%`;
            editor.querySelector("[data-kpi-weight-bar]").value = Math.min(total, 100);
            editor.querySelector("[data-kpi-owner-warning]").hidden = !editor.dataset.kpiOriginalOwner || editor.dataset.kpiOriginalOwner === field("EmployeeId").value;
            const measurementChanged = editor.dataset.kpiHasActual === "true" &&
                (field("Direction").value !== editor.dataset.kpiPublishedDirection ||
                field("Unit").value.trim().toLowerCase() !== (editor.dataset.kpiPublishedUnit || "").trim().toLowerCase() ||
                field("RollupMode").value !== editor.dataset.kpiPublishedSource);
            editor.querySelectorAll("[data-kpi-measure-warning]").forEach(warning => warning.hidden = !measurementChanged);
        }
        function showError(input) {
            const panel = input.closest("[role='tabpanel']");
            if (!panel) return;
            const tab = document.getElementById(panel.getAttribute("aria-labelledby"));
            tab.dataset.tabError = "";
            tab.click();
        }
        form.addEventListener("input", sync);
        form.addEventListener("change", sync);
        let firstInvalid = null;
        form.addEventListener("invalid", event => {
            const input = event.target;
            const panel = input.closest("[role='tabpanel']");
            if (panel) document.getElementById(panel.getAttribute("aria-labelledby")).dataset.tabError = "";
            if (!firstInvalid) {
                firstInvalid = input;
                showError(input);
                queueMicrotask(() => {
                    firstInvalid.focus();
                    firstInvalid.scrollIntoView({block:"nearest"});
                    firstInvalid = null;
                });
            }
        }, true);
        form.addEventListener("submit", async event => {
            if (!siteForm) {
                editor.dataset.dirty = "false";
                save?.setAttribute("aria-busy", "true");
                return;
            }
            event.preventDefault();
            if (editor.dataset.saving === "true") return;
            const endpoint = new URL(form.action);
            endpoint.searchParams.set("handler", "SiteEditor");
            const error = form.querySelector("[data-site-editor-error]");
            error.hidden = true;
            editor.dataset.saving = "true";
            save.disabled = true;
            save.setAttribute("aria-busy", "true");
            try {
                const response = await fetch(endpoint, { method: "POST", body: new FormData(form), credentials: "same-origin" });
                if (response.status === 422) {
                    const markup = new DOMParser().parseFromString(await response.text(), "text/html");
                    const validation = markup.querySelector("[data-kpi-editor] .validation-summary-errors");
                    if (!validation) throw new Error("Missing validation feedback");
                    const summary = form.querySelector("[data-valmsg-summary], .validation-summary-valid, .validation-summary-errors");
                    summary.replaceChildren(...Array.from(validation.childNodes, node => document.importNode(node, true)));
                    summary.className = validation.className;
                    summary.focus();
                } else if (response.ok) {
                    const result = await response.json();
                    location.assign(result.redirect);
                    return;
                } else {
                    throw new Error("Site objective save failed");
                }
            } catch {
                error.hidden = false;
            } finally {
                delete editor.dataset.saving;
                save.disabled = false;
                save.removeAttribute("aria-busy");
            }
        });
        editor.addEventListener("cancel", event => {
            if (editor.dataset.saving === "true" ||
                editor.dataset.dirty === "true" && !confirm(t("Discard unsaved KPI changes?"))) event.preventDefault();
        });
        if (!editor.open) editor.showModal();
        editor.querySelectorAll("[data-sliding-tabs]").forEach(list => window.hrmsSlidingTabs?.measure(list));
        sync();
        const errors = fields.filter(input=>input.classList.contains("input-validation-error"));
        errors.forEach(input => {
            const panel = input.closest("[role='tabpanel']");
            if (panel) document.getElementById(panel.getAttribute("aria-labelledby")).dataset.tabError = "";
        });
        if (errors.length) { showError(errors[0]); errors[0].focus(); errors[0].scrollIntoView({block:"nearest"}); }
    }
    const expansions = new WeakMap();
    function setExpanded(details, open) {
        const previous = expansions.get(details);
        if ((previous?.open ?? details.open) === open) return;
        const start = details.getBoundingClientRect().height;
        previous?.animation.cancel();
        expansions.delete(details);
        if (motion.matches || typeof details.animate !== "function") {
            details.open = open;
            return;
        }
        details.open = true;
        const style = getComputedStyle(details);
        const padding = parseFloat(style.paddingTop) + parseFloat(style.paddingBottom);
        const border = parseFloat(style.borderTopWidth) + parseFloat(style.borderBottomWidth);
        const end = open ? details.scrollHeight + border : details.querySelector("summary").offsetHeight + padding + border;
        const animation = details.animate([{ height: `${start}px`, overflow:"hidden" }, { height: `${end}px`, overflow:"hidden" }], { duration:200,easing:"ease-out" });
        expansions.set(details, { animation, open });
        animation.finished.then(() => {
            if (expansions.get(details)?.animation !== animation) return;
            details.open = open;
            expansions.delete(details);
        }, () => {});
    }
    window.hrmsCorporateKpiRedesign = attach;
    document.addEventListener("hrms:page-ready", attach);
    attach();
})();
