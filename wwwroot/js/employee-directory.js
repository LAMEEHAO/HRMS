(() => {
    if (window.employeeDirectoryInitialized) return;
    window.employeeDirectoryInitialized = true;

    const root = () => document.querySelector("[data-directory-ui]");
    const rows = (directory) => [...directory.querySelectorAll("[data-directory-row]")];
    const selected = (directory) => rows(directory).filter(row => row.querySelector("[data-directory-select]").checked);
    const mobile = matchMedia("(max-width: 699px)");
    const compactTable = matchMedia("(700px <= width <= 1100px)");
    const reducedMotion = matchMedia("(prefers-reduced-motion: reduce)");
    let layout = "table";
    let timer;
    let filterRequest;
    let previewRequest;
    let bulkSizeObserver;

    function applyLayout(directory) {
        directory.dataset.layout = mobile.matches ? "cards" : layout;
        directory.querySelectorAll("[data-directory-layout]").forEach(button => {
            button.disabled = mobile.matches && button.dataset.directoryLayout === "table";
            button.setAttribute("aria-pressed", String(button.dataset.directoryLayout === directory.dataset.layout));
        });
        applyColumns(directory);
    }

    function updateSelection(directory) {
        const chosen = selected(directory);
        const all = directory.querySelector("[data-directory-select-all]");
        all.checked = chosen.length > 0 && chosen.length === rows(directory).length;
        all.indeterminate = chosen.length > 0 && !all.checked;
        directory.querySelector("[data-directory-bulk]").hidden = !chosen.length;
        directory.querySelector("[data-directory-selected]").textContent = (window.t?.("{0} selected", chosen.length) ?? (chosen.length + " selected"));
    }

    function renderChips(form) {
        const container = form.querySelector("[data-directory-chips]");
        const fields = [...form.querySelectorAll("select, input[name=Search], input[type=checkbox][name=ConfirmationDue]")]
            .filter(input => input.type === "checkbox" ? input.checked : input.value.trim() && input.value !== "all");
        const count = form.querySelector("[data-directory-filter-count]");
        count.hidden = fields.length === 0;
        count.textContent = fields.length;
        form.querySelector(".directory-clear").hidden = !fields.length;
        renderSearchClear(form);
        container.replaceChildren(...fields.map(input => {
            const button = document.createElement("button");
            const label = input.selectedOptions?.[0]?.textContent || (input.type === "checkbox" ? input.closest("label").querySelector(".employee-confirmation-control span").textContent : input.value.trim());
            button.type = "button";
            button.className = "directory-chip";
            button.dataset.directoryRemove = input.name;
            button.textContent = label + " ×";
            button.setAttribute("aria-label", window.t?.("Remove filter {0}", label) ?? ("Remove filter " + label));
            return button;
        }));
    }

    function renderSearchClear(form) {
        form.querySelector("[data-directory-search-clear]").hidden = form.elements.Search.value.length === 0;
    }

    async function refresh(form) {
        if (!form.isConnected) return;
        filterRequest?.abort();
        const request = new AbortController();
        filterRequest = request;
        const directory = form.closest("[data-directory-ui]");
        const register = form.closest("[data-directory-register]");
        const url = new URL(form.action);
        url.search = new URLSearchParams(new FormData(form)).toString();
        const results = register.querySelector(".directory-table-wrap");
        const loading = register.querySelector("[data-directory-loading]");
        const skeletonTimer = setTimeout(() => { loading.hidden = false; }, 160);
        results.setAttribute("aria-busy", "true");
        try {
            const response = await fetch(url, { signal: request.signal });
            if (!response.ok) throw new Error();
            const next = new DOMParser().parseFromString(await response.text(), "text/html");
            const incoming = next.querySelector("[data-directory-register]");
            if (!incoming) throw new Error();
            if (!form.isConnected || request.signal.aborted) return;
            results.replaceChildren(...incoming.querySelector(".directory-table-wrap").children);
            register.querySelector(".directory-chip[role=status]").textContent = incoming.querySelector(".directory-chip[role=status]").textContent;
            register.querySelector(".company-pagination")?.remove();
            const pagination = incoming.querySelector(".company-pagination");
            if (pagination) results.after(pagination);
            const setLinks = (selector) => directory.querySelectorAll(selector).forEach((link, index) => {
                const replacement = next.querySelectorAll(selector)[index];
                if (replacement) link.href = new URL(replacement.getAttribute("href"), response.url);
            });
            setLinks(".employee-metric-grid > a");
            setLinks("[data-directory-pdf]");
            const reset = directory.querySelector(".directory-clear");
            const resetPath = next.querySelector(".directory-clear")?.getAttribute("href");
            if (resetPath) reset.href = new URL(resetPath, response.url);
            history.replaceState(history.state, "", response.url);
            updateSelection(directory);
            applyColumns(directory);
        } catch (error) {
            if (error.name !== "AbortError" && form.isConnected) location.assign(url);
        } finally {
            clearTimeout(skeletonTimer);
            if (filterRequest === request) {
                loading.hidden = true;
                results.removeAttribute("aria-busy");
            }
        }
    }

    function applyColumns(directory) {
        directory.querySelectorAll("[data-directory-column]").forEach(input => {
            const column = input.dataset.directoryColumn;
            if (input.dataset.userChoice !== "true") {
                input.checked = directory.dataset.layout !== "table" || !compactTable.matches || column !== "Join date";
            }
            directory.querySelectorAll("[data-column]").forEach(cell => {
                if (cell.dataset.column === column) cell.hidden = !input.checked;
            });
        });
    }

    function downloadRows(directory, onlySelected) {
        const employees = onlySelected ? selected(directory) : rows(directory);
        if (!employees.length) return;
        const protect = (value = "") => {
            const neutral = /^[\s]*[=+@-]|^[\t\r\n]/u.test(value) ? "'" + value : value;
            return '"' + neutral.replaceAll('"', '""') + '"';
        };
        const records = [["Employee ID", "Employee", "Work email", "Organisation", "Position", "Join date", "Status"],
            ...employees.map(row => [row.dataset.number, row.dataset.name, row.dataset.email,
                ...["Organisation", "Position", "Join date", "Status"].map(column => row.querySelector('[data-column="' + column + '"]').dataset.sortValue)])];
        const url = URL.createObjectURL(new Blob(["\uFEFF", records.map(fields => fields.map(protect).join(",")).join("\r\n")], { type: "text/csv;charset=utf-8" }));
        const anchor = document.createElement("a");
        anchor.href = url;
        anchor.download = "employees.csv";
        anchor.click();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    }

    async function preview(directory, link) {
        const drawer = directory.querySelector("[data-directory-drawer]");
        drawer.querySelector("h2").textContent = window.t?.("Employee quick view") ?? "Employee quick view";
        const content = drawer.querySelector("[data-directory-drawer-content]");
        drawer.querySelector("[data-directory-full-profile]").href = link.href;
        drawer.querySelector("footer").hidden = false;
        previewRequest?.abort();
        const request = new AbortController();
        previewRequest = request;
        content.replaceChildren(Object.assign(document.createElement("div"), { className: "directory-skeleton" }));
        content.setAttribute("aria-busy", "true");
        if (!drawer.open) drawer.showModal();
        try {
            const response = await fetch(link.href, { signal: request.signal });
            if (!response.ok) throw new Error();
            const template = new DOMParser().parseFromString(await response.text(), "text/html").querySelector("[data-directory-preview]");
            if (!template) throw new Error();
            if (!request.signal.aborted) content.replaceChildren(template.content.cloneNode(true));
        } catch (error) {
            if (error.name !== "AbortError") content.textContent = window.t?.("Could not load the preview. Open the full profile to try again.") ?? "Could not load the preview. Open the full profile to try again.";
        } finally {
            if (previewRequest === request) content.removeAttribute("aria-busy");
        }
    }

    document.addEventListener("load", event => {
        if (event.target.matches?.(".directory-avatar img")) event.target.dataset.loaded = "true";
    }, true);

    document.addEventListener("error", event => {
        if (event.target.matches?.(".directory-avatar img")) event.target.remove();
    }, true);

    function initializeEmployeeDialog(directory) {
        const dialog = directory.querySelector("[data-directory-employee-dialog]");
        if (!dialog) return;
        const frame = dialog.querySelector("iframe");
        const heading = dialog.querySelector("[data-employee-dialog-title]");
        const closeButton = dialog.querySelector('form[method="dialog"] button');
        const skeleton = dialog.querySelector("[data-directory-reporting-skeleton]");
        const wiredDocuments = new WeakSet();
        let next;
        let importCompleted = false;

        function restoreFrame(restoreFocus) {
            const { frame: child, trigger } = next;
            next = undefined;
            child.remove();
            frame.inert = false;
            frame.removeAttribute("data-popup-suspended");
            frame.removeAttribute("aria-hidden");
            skeleton.hidden = true;
            heading.textContent = frame.title;
            if (restoreFocus) trigger.focus({ preventScroll: true });
        }

        function requestClose(event) {
            event.preventDefault();
            const activeFrame = next?.frame ?? frame;
            const form = activeFrame.contentDocument?.querySelector("[data-add-employee-form], [data-employee-form]");
            if (form && !form.dispatchEvent(new Event("employee-popup-close-request", { cancelable: true }))) return;
            if (next) restoreFrame(true);
            else dialog.close();
        }

        function openNext(event, link) {
            if (next || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
            const url = new URL(link.href);
            if (url.origin !== location.origin || url.protocol !== location.protocol) return;
            event.preventDefault();

            // Keep the source document mounted at its original size so closing restores its exact state.
            url.searchParams.set("popup", "1");
            const child = document.createElement("iframe");
            child.title = link.dataset.employeePopupNext;
            const returnUrl = new URL(link.ownerDocument.URL);
            returnUrl.searchParams.delete("popup");
            next = { frame: child, trigger: link, returnUrl: returnUrl.href };
            closeButton.focus();
            frame.inert = true;
            frame.setAttribute("data-popup-suspended", "");
            frame.setAttribute("aria-hidden", "true");
            heading.textContent = child.title;
            skeleton.hidden = false;
            child.addEventListener("load", () => onLoad(child));
            child.src = url.href;
            dialog.append(child);
        }

        dialog.addEventListener("cancel", requestClose);
        dialog.querySelector('form[method="dialog"]')?.addEventListener("submit", requestClose);
        frame.addEventListener("load", () => onLoad(frame));
        frame.addEventListener("reporting-chart-ready", () => onLoad(frame));

        function onLoad(loadedFrame) {
            if (!dialog.open || loadedFrame !== (next?.frame ?? frame) || !loadedFrame.contentDocument) return;
            const documentInFrame = loadedFrame.contentDocument;
            if (documentInFrame.URL === "about:blank" || wiredDocuments.has(documentInFrame)) return;
            skeleton.hidden = true;
            importCompleted ||= Boolean(documentInFrame.querySelector('[data-import-completed="true"]'));
            const loginUpdate = documentInFrame.querySelector("[data-directory-login-update]");
            if (loginUpdate) {
                const row = rows(directory).find(item => item.dataset.employeeId === loginUpdate.dataset.directoryLoginUpdate);
                if (row) {
                    row.querySelector(".directory-account-icon")?.remove();
                    const warning = loginUpdate.content.querySelector(".directory-account-icon");
                    if (warning) row.querySelector(".directory-employee-name").append(warning.cloneNode(true));
                    if ((row.dataset.email || "") !== (loginUpdate.dataset.email || "")) {
                        row.dataset.email = loginUpdate.dataset.email || "";
                        row.querySelector(".employee-account-meta").replaceWith(loginUpdate.content.querySelector(".employee-account-meta").cloneNode(true));
                    }
                }
            }
            if (!documentInFrame.querySelector(".company-alert.error")) {
                documentInFrame.querySelector(".import-preview")?.scrollIntoView();
            }
            if (documentInFrame.querySelector("[data-salary-popup-done='true']")) {
                const msg = documentInFrame.querySelector("[data-salary-popup-done]")?.dataset.salaryMessage;
                if (next) {
                    restoreFrame(false);
                    skeleton.hidden = false;
                    frame.contentWindow?.location.reload();
                    if (msg) window.hrmsToast?.show({ type: "success", message: msg });
                } else {
                    if (msg) {
                        try { sessionStorage.setItem("hrms_flash_success_toast", msg); } catch {}
                    }
                    dialog.close();
                    location.reload();
                }
                return;
            }
            if (documentInFrame.querySelector("[data-employee-directory-refresh]")) {
                location.reload();
                return;
            }
            const result = documentInFrame.querySelector("[data-add-employee-result], [data-employee-edit-result]");
            if (result && new URL(result.href).origin === location.origin) {
                location.assign(result.href);
                return;
            }
            const title = documentInFrame.querySelector("[data-employee-popup-title]")?.dataset.employeePopupTitle;
            if (title) {
                heading.textContent = title;
                loadedFrame.title = title;
            }
            if (next) {
                const back = documentInFrame.querySelector("[data-employee-details-back]");
                if (back) {
                    back.textContent = next.trigger.dataset.employeePopupReturn;
                    back.href = next.returnUrl;
                }
            }
            wiredDocuments.add(documentInFrame);
            documentInFrame.addEventListener("click", event => {
                if (event.defaultPrevented || loadedFrame !== (next?.frame ?? frame)) return;
                const link = event.target.closest("[data-employee-popup-next]");
                if (link) openNext(event, link);
                else if (event.target.closest("[data-employee-popup-close]") &&
                    !event.metaKey && !event.ctrlKey && !event.shiftKey && !event.altKey) requestClose(event);
            });
            documentInFrame.addEventListener("keydown", event => {
                if (!event.defaultPrevented && event.key === "Escape" && !documentInFrame.querySelector("dialog[open]")) {
                    requestClose(event);
                }
            });
            documentInFrame.addEventListener("employee-popup-discard", () => {
                if (next) restoreFrame(true);
                else dialog.close();
            });
            documentInFrame.querySelector("[data-add-employee-form]")?.addEventListener("submit", event => {
                const form = event.currentTarget;
                if (form.dataset.addEmployeeSubmitting === "true") {
                    event.preventDefault();
                    return;
                }
                form.dataset.addEmployeeSubmitting = "true";
                if (event.submitter) event.submitter.disabled = true;
            });
        }
        dialog.addEventListener("close", () => {
            if (next) restoreFrame(false);
            frame.removeAttribute("src");
            if (importCompleted) location.reload();
        });

        const autoOpenUrl = directory.dataset.autoOpenDetailsUrl;
        if (autoOpenUrl) {
            delete directory.dataset.autoOpenDetailsUrl;
            try {
                const clean = new URL(location.href);
                if (clean.searchParams.has("openDetailsId")) {
                    clean.searchParams.delete("openDetailsId");
                    history.replaceState(history.state, "", clean.pathname + clean.search + clean.hash);
                }
            } catch {}
            const autoTitle = directory.dataset.autoOpenDetailsTitle || "Employee details";
            heading.textContent = autoTitle;
            frame.title = autoTitle;
            skeleton.hidden = false;
            frame.src = autoOpenUrl;
            if (!dialog.open) dialog.showModal();
        }
    }

    function showEmployeeActions(directory, employees, action, title) {
        const drawer = directory.querySelector("[data-directory-drawer]");
        const content = drawer.querySelector("[data-directory-drawer-content]");
        const actions = employees.flatMap(item => {
            const control = item.querySelector('[data-directory-action="' + action + '"]');
            if (!control) return [];
            const section = document.createElement("section");
            const name = document.createElement("h3");
            name.textContent = item.dataset.name;
            if (action === "shift") {
                const form = control.querySelector("form").cloneNode(true);
                const select = form.querySelector("select");
                select.id += "-selection";
                form.querySelector("label").htmlFor = select.id;
                section.append(name, form);
            }
            else section.append(name, control.cloneNode(true));
            return [section];
        });
        drawer.querySelector("h2").textContent = title;
        content.replaceChildren(...actions);
        content.querySelector(".employee-shift-form select")?.setAttribute("autofocus", "");
        if (!actions.length) content.textContent = window.t?.("This action is unavailable for the selected employees.") ?? "This action is unavailable for the selected employees.";
        drawer.querySelector("footer").hidden = true;
        drawer.showModal();
    }

    document.addEventListener("click", event => {
        const directory = root();
        if (!directory) return;
        directory.querySelectorAll(":is([data-directory-header-menu], [data-directory-row-menu], .directory-columns)[open]").forEach(menu => {
            if (!menu.contains(event.target)) {
                menu.open = false;
                menu.querySelector(".employee-shift-dropdown[open]")?.removeAttribute("open");
            }
        });
        if (!directory.contains(event.target)) return;
        const menuItem = event.target.closest(".directory-header-popover :is(a, button)");
        if (menuItem) {
            const menu = menuItem.closest("details");
            menu.open = false;
            menu.querySelector("summary").focus();
        }
        const popupLink = event.target.closest("[data-employee-popup]");
        if (popupLink && event.button === 0 && !event.metaKey && !event.ctrlKey && !event.shiftKey && !event.altKey) {
            const dialog = directory.querySelector("[data-directory-employee-dialog]");
            if (dialog && !dialog.open) {
                event.preventDefault();
                const menu = popupLink.closest("[data-directory-row-menu]");
                if (menu) {
                    menu.open = false;
                    menu.querySelector("summary").focus();
                }
                popupLink.closest("[data-directory-drawer]")?.close();
                const url = new URL(popupLink.href);
                url.searchParams.set("popup", "1");
                const title = popupLink.dataset.employeePopup;
                dialog.querySelector("[data-employee-dialog-title]").textContent = title;
                const frame = dialog.querySelector("iframe");
                frame.title = title;
                const reporting = popupLink.hasAttribute("data-reporting-popup");
                dialog.classList.toggle("directory-reporting-dialog", reporting);
                dialog.querySelector("[data-directory-reporting-skeleton]").hidden = !reporting;
                frame.src = url.href;
                dialog.showModal();
                return;
            }
        }
        const button = event.target.closest("button");
        const row = event.target.closest("[data-directory-row]");
        const link = event.target.closest("[data-directory-preview-link]");
        if (!event.metaKey && !event.ctrlKey && !event.shiftKey && !event.altKey &&
            (link || (row && !event.target.closest("button, a, input, select, label, details, [tabindex]")))) {
            event.preventDefault();
            preview(directory, link || row.querySelector("[data-directory-preview-link]"));
        }
        if (!button) return;
        if (button.matches("[data-directory-search-clear]")) {
            const form = button.form;
            clearTimeout(timer);
            form.elements.Search.value = "";
            form.elements.Search.focus();
            renderChips(form);
            refresh(form);
        }
        if (button.matches("[data-directory-close]")) {
            previewRequest?.abort();
            button.closest("dialog").close();
        }
        if (button.matches("[data-directory-filter-toggle]")) {
            setFilterPanel(button, button.getAttribute("aria-expanded") !== "true");
        }
        if (button.matches("[data-directory-columns-reset]")) {
            directory.querySelectorAll("[data-directory-column]").forEach(input => {
                delete input.dataset.userChoice;
            });
            applyColumns(directory);
        }
        if (button.matches("[data-directory-layout]")) {
            layout = button.dataset.directoryLayout;
            applyLayout(directory);
        }
        if (button.matches("[data-directory-clear-selection]")) {
            const checkboxes = selected(directory).map(item => item.querySelector("[data-directory-select]"));
            checkboxes.forEach(checkbox => { checkbox.checked = false; });
            updateSelection(directory);
            checkboxes[0]?.focus({ preventScroll: true });
        }
        if (button.matches("[data-directory-export]")) downloadRows(directory, button.dataset.directoryExport === "selected");
        if (button.matches("[data-directory-remove]")) {
            clearTimeout(timer);
            const form = button.closest("form");
            const input = form.querySelector('[name="' + button.dataset.directoryRemove + '"]');
            if (input.type === "checkbox") input.checked = false;
            else input.value = input.name === "LoginAccess" || input.name === "Status" ? "all" : "";
            const filterPanel = input.closest("[data-directory-filter-panel]");
            (filterPanel?.hidden ? form.querySelector("[data-directory-filter-toggle]") : input).focus();
            renderChips(form);
            refresh(form);
        }
        if (button.matches("[data-directory-sort]")) {
            const column = button.dataset.directorySort;
            const header = button.closest("th");
            const ascending = header.getAttribute("aria-sort") !== "ascending";
            directory.querySelectorAll("[aria-sort]").forEach(th => {
                th.removeAttribute("aria-sort");
                th.querySelector("button span").textContent = "↕";
            });
            header.setAttribute("aria-sort", ascending ? "ascending" : "descending");
            button.querySelector("span").textContent = ascending ? "↑" : "↓";
            const value = item => item.querySelector('[data-column="' + column + '"]').dataset.sortValue || "";
            directory.querySelector("table.directory-table tbody").append(...rows(directory).sort((a, b) =>
                value(a).localeCompare(value(b), undefined, { numeric: true }) * (ascending ? 1 : -1)));
        }
        if (button.matches("[data-directory-bulk-action]")) {
            showEmployeeActions(directory, selected(directory), button.dataset.directoryBulkAction, button.textContent.trim());
        }
    }, true);

    document.addEventListener("keydown", event => {
        const directory = root();
        if (!directory || directory.querySelector("dialog[open]")) return;
        const headerMenu = event.target.closest?.("[data-directory-header-menu]");
        if (headerMenu && ["ArrowDown", "ArrowUp", "Home", "End"].includes(event.key)) {
            if (!headerMenu.open && (event.key === "Home" || event.key === "End")) return;
            event.preventDefault();
            headerMenu.open = true;
            const items = [...headerMenu.querySelectorAll("a, button")].filter(item => item.getClientRects().length);
            if (!items.length) return;
            const current = items.indexOf(document.activeElement);
            const last = items.length - 1;
            let next = 0;
            if (event.key === "End") next = last;
            if (event.key === "ArrowDown") next = current === last ? 0 : current + 1;
            if (event.key === "ArrowUp") next = current <= 0 ? last : current - 1;
            items[next].focus();
            return;
        }
        if (event.key !== "Escape") return;
        const openHeaderMenu = directory.querySelector("[data-directory-header-menu][open]");
        if (openHeaderMenu) {
            openHeaderMenu.open = false;
            if (openHeaderMenu === headerMenu) {
                event.preventDefault();
                openHeaderMenu.querySelector("summary").focus();
                return;
            }
        }
        const filterToggle = directory.querySelector('[data-directory-filter-toggle][aria-expanded="true"]');
        if (filterToggle && (event.target === filterToggle || event.target.closest?.("[data-directory-filter-panel]"))) {
            event.preventDefault();
            setFilterPanel(filterToggle, false);
            filterToggle.focus();
            return;
        }
        const panel = event.target.closest?.("details[open]") ?? directory?.querySelector("[data-directory-row-menu][open]");
        if (panel && directory?.contains(panel)) {
            event.preventDefault();
            panel.open = false;
            panel.querySelector("summary").focus();
        }
    });
    document.addEventListener("change", event => {
        const directory = event.target.closest("[data-directory-ui]");
        if (!directory) return;
        const input = event.target;
        if (input.matches("[data-directory-select-all]")) {
            rows(directory).forEach(row => { row.querySelector("[data-directory-select]").checked = input.checked; });
        }
        if (input.matches("[data-directory-select], [data-directory-select-all]")) updateSelection(directory);
        if (input.matches("[data-directory-column]")) {
            input.dataset.userChoice = "true";
            applyColumns(directory);
        }
        if (input.matches("[data-directory-page-choice]")) {
            const form = directory.querySelector("[data-directory-filters]");
            form.querySelector("[data-directory-page-size]").value = input.value;
            refresh(form);
        }
        if (input.name && input.name !== "Search" && input.closest("[data-directory-filters]")) {
            clearTimeout(timer);
            renderChips(input.form);
            refresh(input.form);
        }
    });
    document.addEventListener("input", event => {
        if (!event.target.matches("[data-directory-filters] input[name=Search]")) return;
        clearTimeout(timer);
        filterRequest?.abort();
        const form = event.target.form;
        renderSearchClear(form);
        timer = setTimeout(() => { renderChips(form); refresh(form); }, 260);
    });
    document.addEventListener("submit", event => {
        if (!event.target.matches("[data-directory-filters]")) return;
        event.preventDefault();
        clearTimeout(timer);
        renderChips(event.target);
        refresh(event.target);
    }, true);

    const floatingMenus = ":is([data-directory-row-menu], [data-directory-header-menu], .directory-columns)";
    function positionMenu(menu) {
        const panel = menu.querySelector(":scope > div");
        const anchor = menu.querySelector(":scope > summary");
        if (!panel || !anchor?.getClientRects().length) return;
        const { top, bottom } = anchor.getBoundingClientRect();
        const topbarBottom = document.querySelector(".dashboard-topbar")?.getBoundingClientRect().bottom ?? 0;
        const gap = menu.matches("[data-directory-row-menu]") ? 6 : 8;
        const above = top - Math.max(8, topbarBottom) - gap;
        const below = document.documentElement.clientHeight - bottom - gap - 8;
        const style = getComputedStyle(panel);
        const height = panel.scrollHeight + parseFloat(style.borderTopWidth) + parseFloat(style.borderBottomWidth);
        const opensAbove = height > below && above > below;
        menu.dataset.menuPlacement = opensAbove ? "above" : "below";
        panel.style.setProperty("--directory-menu-height", Math.max(0, opensAbove ? above : below) + "px");
    }

    function positionOpenMenus() {
        root()?.querySelectorAll(floatingMenus + "[open]").forEach(positionMenu);
    }

    document.addEventListener("toggle", event => {
        const disclosure = event.target;
        if (!root()?.contains(disclosure)) return;
        if (disclosure.matches(floatingMenus + "[open]")) positionMenu(disclosure);
        if (!disclosure.matches(".employee-shift-dropdown")) return;
        const menu = disclosure.closest("[data-directory-row-menu][open]");
        if (!menu) return;
        positionMenu(menu);
        if (!disclosure.open) return;
        const panel = menu.querySelector(".directory-row-popover");
        const form = disclosure.querySelector("form");
        const panelBounds = panel.getBoundingClientRect();
        const formBounds = form.getBoundingClientRect();
        if (formBounds.bottom > panelBounds.bottom) {
            panel.scrollTop += Math.min(formBounds.bottom - panelBounds.bottom + 8, formBounds.top - panelBounds.top);
        }
    }, true);
    document.addEventListener("scroll", event => {
        if (!event.target.closest?.("[data-menu-placement] > div")) positionOpenMenus();
    }, true);
    window.addEventListener("resize", positionOpenMenus);

    function setFilterPanel(toggle, expanded) {
        toggle.setAttribute("aria-expanded", String(expanded));
        document.getElementById(toggle.getAttribute("aria-controls")).hidden = !expanded;
    }

    function initialize() {
        const directory = root();
        if (directory?.dataset.ready) return;
        bulkSizeObserver?.disconnect();
        if (!directory) return;
        directory.dataset.ready = "true";
        const bulkBar = directory.querySelector("[data-directory-bulk]");
        if (bulkBar && typeof ResizeObserver === "function") {
            const register = bulkBar.closest("[data-directory-register]");
            bulkSizeObserver = new ResizeObserver(() => {
                register.style.setProperty("--directory-bulk-height", bulkBar.offsetHeight + "px");
            });
            bulkSizeObserver.observe(bulkBar);
        }
        applyLayout(directory);
        initializeEmployeeDialog(directory);
        try {
            const flashToast = sessionStorage.getItem("hrms_flash_success_toast");
            if (flashToast) {
                sessionStorage.removeItem("hrms_flash_success_toast");
                window.hrmsToast?.show({ type: "success", message: flashToast });
            }
        } catch {}
        directory.querySelectorAll(".directory-avatar img").forEach(img => {
            if (img.complete && img.naturalWidth) img.dataset.loaded = "true";
        });
        const form = directory.querySelector("[data-directory-filters]");
        if (form) {
            const toggle = form.querySelector("[data-directory-filter-toggle]");
            setFilterPanel(toggle, false);
            toggle.hidden = false;
            renderChips(form);
        }
        directory.querySelector("[data-directory-drawer]")?.addEventListener("close", event => {
            previewRequest?.abort();
            event.target.querySelector("footer").hidden = false;
            event.target.querySelector("[data-directory-drawer-content]").replaceChildren();
        });
        if (!reducedMotion.matches) directory.querySelectorAll("[data-directory-count]").forEach(count => {
            const target = Number(count.dataset.directoryCount);
            const start = performance.now();
            function tick(now) {
                const progress = Math.min(1, (now - start) / 220);
                count.textContent = Math.round(target * progress);
                if (progress < 1) requestAnimationFrame(tick);
            }
            if (target) requestAnimationFrame(tick);
        });
    }
    [mobile, compactTable].forEach(query => query.addEventListener("change", () => {
        const directory = root();
        if (directory) applyLayout(directory);
    }));
    document.addEventListener("hrms:page-ready", initialize);
    initialize();
})();
