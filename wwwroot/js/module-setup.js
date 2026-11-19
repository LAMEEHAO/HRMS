// Module Setup page: tree filtering, expand/collapse, add-page shortcut,
// type-driven field visibility, icon preview, and confirmation prompts.
// Progressive enhancement only. All rules are enforced again on the server.
(function () {
    "use strict";

    var root = document.querySelector("[data-ms-root]");
    if (!root) return;

    // ---- Expand / collapse -------------------------------------------------
    function setCollapsed(item, collapsed) {
        var children = item.querySelector(":scope > .ms-tree-children");
        if (!children) return;
        children.hidden = collapsed;
        item.setAttribute("aria-expanded", collapsed ? "false" : "true");
        var toggle = item.querySelector(":scope > .ms-tree-row [data-ms-toggle]");
        if (toggle) toggle.classList.toggle("collapsed", collapsed);
    }

    root.addEventListener("click", function (event) {
        var toggle = event.target.closest("[data-ms-toggle]");
        if (toggle) {
            event.preventDefault();
            var item = toggle.closest(".ms-tree-item");
            var children = item.querySelector(":scope > .ms-tree-children");
            setCollapsed(item, children ? !children.hidden : false);
        }
    });

    var expandAll = root.querySelector("[data-ms-expand-all]");
    var collapseAll = root.querySelector("[data-ms-collapse-all]");
    if (expandAll) {
        expandAll.addEventListener("click", function () {
            root.querySelectorAll(".ms-tree-item").forEach(function (i) { setCollapsed(i, false); });
        });
    }
    if (collapseAll) {
        collapseAll.addEventListener("click", function () {
            // Collapse every group, including the top-level ones.
            root.querySelectorAll(".ms-tree-item").forEach(function (i) { setCollapsed(i, true); });
        });
    }

    // ---- Search / filter ---------------------------------------------------
    var filterInput = root.querySelector("[data-ms-filter]");
    var noMatches = root.querySelector("[data-ms-no-matches]");
    if (filterInput) {
        filterInput.addEventListener("input", function () {
            var term = filterInput.value.trim().toLowerCase();
            var rows = root.querySelectorAll(".ms-tree-row");
            var anyVisible = false;

            if (term === "") {
                root.querySelectorAll(".ms-tree-item").forEach(function (i) {
                    i.hidden = false;
                    setCollapsed(i, false);
                });
                if (noMatches) noMatches.hidden = true;
                return;
            }

            // Hide everything first.
            root.querySelectorAll(".ms-tree-item").forEach(function (i) { i.hidden = true; });

            rows.forEach(function (row) {
                var hay = row.getAttribute("data-ms-search") || "";
                if (hay.indexOf(term) === -1) return;
                anyVisible = true;
                // Reveal this node and all ancestors, expanding them.
                var item = row.closest(".ms-tree-item");
                while (item) {
                    item.hidden = false;
                    var children = item.querySelector(":scope > .ms-tree-children");
                    if (children) { children.hidden = false; item.setAttribute("aria-expanded", "true"); }
                    item = item.parentElement ? item.parentElement.closest(".ms-tree-item") : null;
                }
            });

            if (noMatches) noMatches.hidden = anyVisible;
        });
        // A persisted search must be applied after navigation as well as typing.
        if (filterInput.value) filterInput.dispatchEvent(new Event("input"));
    }

    var statusSelect = root.querySelector("[data-ms-status]");
    if (statusSelect) statusSelect.addEventListener("change", function () {
        statusSelect.form.requestSubmit();
    });

    root.querySelectorAll("[data-ms-archive-form], [data-ms-restore-form]").forEach(function (lifecycleForm) {
        function refreshDestination() {
            var select = lifecycleForm.querySelector("select");
            if (!select) return;
            var moving = lifecycleForm.querySelector("input[name='moveChildren']:checked");
            var replacing = lifecycleForm.querySelector("input[name='replaceParent']");
            select.disabled = replacing ? !replacing.checked : !(moving && moving.value === "true");
        }
        lifecycleForm.addEventListener("change", refreshDestination);
        refreshDestination();
    });

    // Keep the search when selecting a module without a full filter submission.
    root.addEventListener("click", function (event) {
        var link = event.target.closest(".ms-tree-link");
        if (link && filterInput) {
            var url = new URL(link.href, window.location.href);
            if (filterInput.value.trim()) url.searchParams.set("q", filterInput.value.trim());
            else url.searchParams.delete("q");
            link.href = url.href;
        }
    });

    // ---- Keyboard: arrow keys move between rows, Enter selects -------------
    root.addEventListener("keydown", function (event) {
        if (event.key !== "ArrowDown" && event.key !== "ArrowUp") return;
        var links = Array.prototype.slice.call(root.querySelectorAll(".ms-tree-item:not([hidden]) > .ms-tree-row .ms-tree-link"));
        var index = links.indexOf(document.activeElement);
        if (index === -1) return;
        event.preventDefault();
        var next = event.key === "ArrowDown" ? index + 1 : index - 1;
        if (next >= 0 && next < links.length) links[next].focus();
    });

    // ---- Reveal the currently selected node (expand ancestors, scroll to it) ----
    (function revealSelected() {
        var sel = root.querySelector(".ms-tree-row.selected");
        if (!sel) return;
        var item = sel.closest(".ms-tree-item");
        var ancestor = item ? item.parentElement.closest(".ms-tree-item") : null;
        while (ancestor) {
            setCollapsed(ancestor, false);
            ancestor = ancestor.parentElement ? ancestor.parentElement.closest(".ms-tree-item") : null;
        }
        // Briefly highlight so a freshly added/selected node is obvious. Keep
        // movement inside the tree scroller; scrollIntoView also moves the
        // document and made the whole dashboard appear to jump after a click.
        sel.classList.add("just-selected");
        var scroller = sel.closest(".ms-tree-scroll");
        if (scroller) {
            var selectedRect = sel.getBoundingClientRect();
            var scrollerRect = scroller.getBoundingClientRect();
            if (selectedRect.top < scrollerRect.top || selectedRect.bottom > scrollerRect.bottom) {
                var nextTop = scroller.scrollTop
                    + selectedRect.top - scrollerRect.top
                    - (scroller.clientHeight - selectedRect.height) / 2;
                scroller.scrollTo({ top: Math.max(0, nextTop), behavior: "smooth" });
            }
        }
        setTimeout(function () { sel.classList.remove("just-selected"); }, 2200);
    })();

    // ---- Form: type-driven field visibility + icon preview -----------------
    var form = root.querySelector("[data-ms-form]");
    if (form) {
        var typeSelect = form.querySelector("[data-ms-type]");
        var slugField = form.querySelector("[data-ms-slug-field]");
        var iconField = form.querySelector("[data-ms-icon-field]");
        var parentSelect = form.querySelector("[name='Input.ParentModuleId']");
        var iconSelect = form.querySelector("[data-ms-icon-select]");
        var iconPreview = form.querySelector("[data-ms-icon-preview]");

        function refreshVisibility() {
            var isGroup = typeSelect ? typeSelect.value === "GROUP" : false;
            var isTopLevel = parentSelect ? !parentSelect.value : true;
            if (slugField) slugField.hidden = isGroup;
            if (iconField) iconField.hidden = !(isGroup && isTopLevel);
        }

        if (typeSelect) typeSelect.addEventListener("change", refreshVisibility);
        if (parentSelect) parentSelect.addEventListener("change", refreshVisibility);

        if (iconSelect && iconPreview) {
            iconSelect.addEventListener("change", function () {
                // Preview text label; the SVG is rendered server-side on reload.
                iconPreview.textContent = iconSelect.value || "";
            });
        }

        refreshVisibility();
    }

    // ---- User group member picker: select-all per position + live count ----
    var pickerForm = root.querySelector("[data-ug-picker-form]");
    if (pickerForm) {
        var countEl = pickerForm.querySelector("[data-ug-count]");

        function refreshCount() {
            if (!countEl) return;
            countEl.textContent = pickerForm.querySelectorAll("input[name='userIds']:checked").length;
        }

        // Keeps each position's header checkbox in sync: ticked when every
        // selectable person is chosen, indeterminate when only some are.
        function refreshPositionState(positionId) {
            var header = pickerForm.querySelector("[data-ug-select-all='" + positionId + "']");
            if (!header || header.disabled) return;
            var boxes = pickerForm.querySelectorAll("input[data-ug-position='" + positionId + "']");
            if (boxes.length === 0) return;
            var checked = 0;
            boxes.forEach(function (b) { if (b.checked) checked++; });
            header.checked = checked === boxes.length;
            header.indeterminate = checked > 0 && checked < boxes.length;
        }

        function refreshAllPositions() {
            pickerForm.querySelectorAll("[data-ug-select-all]").forEach(function (header) {
                refreshPositionState(header.getAttribute("data-ug-select-all"));
            });
        }

        // The header checkbox lives inside <summary>, so stop its click from
        // opening/closing the position section.
        pickerForm.querySelectorAll("[data-ug-select-all]").forEach(function (header) {
            header.addEventListener("click", function (event) { event.stopPropagation(); });
        });

        pickerForm.addEventListener("change", function (event) {
            var selectAll = event.target.closest("[data-ug-select-all]");
            if (selectAll) {
                var positionId = selectAll.getAttribute("data-ug-select-all");
                pickerForm
                    .querySelectorAll("input[data-ug-position='" + positionId + "']")
                    .forEach(function (box) { box.checked = selectAll.checked; });
                selectAll.indeterminate = false;
            } else if (event.target.hasAttribute("data-ug-position")) {
                refreshPositionState(event.target.getAttribute("data-ug-position"));
            }
            refreshCount();
        });

        refreshAllPositions();
        refreshCount();
    }

    // ---- Access right matrix: view-implied rule + bulk helpers -------------
    var arForm = root.querySelector("[data-ar-form]");
    if (arForm) {
        var history = [];
        var historyIndex = -1;
        var restoringHistory = false;

        function rowBoxes(moduleId) {
            return arForm.querySelectorAll("[data-ar-row='" + moduleId + "']");
        }
        function viewBox(moduleId) {
            return arForm.querySelector("[data-ar-col='view'][data-ar-row='" + moduleId + "']");
        }
        function rowElement(moduleId) {
            return arForm.querySelector("[data-ar-module-id='" + moduleId + "']");
        }
        function clearRow(moduleId) {
            rowBoxes(moduleId).forEach(function (box) {
                if (!box.disabled) box.checked = false;
            });
        }
        function clearDescendants(moduleId) {
            arForm.querySelectorAll("[data-ar-parent-id='" + moduleId + "']").forEach(function (row) {
                var childId = row.getAttribute("data-ar-module-id");
                clearRow(childId);
                clearDescendants(childId);
            });
        }
        function ensureAncestors(moduleId) {
            var row = rowElement(moduleId);
            var parentId = row ? row.getAttribute("data-ar-parent-id") : "";
            while (parentId) {
                var parentView = viewBox(parentId);
                if (parentView && !parentView.disabled) parentView.checked = true;
                row = rowElement(parentId);
                parentId = row ? row.getAttribute("data-ar-parent-id") : "";
            }
        }

        // Live feedback: without it there is no way to tell whether a bulk action
        // or an individual untick actually registered before pressing Save.
        var viewCountEl = arForm.querySelector("[data-ar-view-count]");
        var emptyWarning = arForm.querySelector("[data-ar-empty-warning]");
        var undoButton = arForm.querySelector("[data-ar-undo]");
        var redoButton = arForm.querySelector("[data-ar-redo]");
        var historyStatus = arForm.querySelector("[data-ar-history-status]");

        function snapshot() {
            return Array.prototype.map.call(
                arForm.querySelectorAll("input[type='checkbox'][data-ar-row]"),
                function (box) { return box.checked; });
        }
        function sameState(left, right) {
            return left.length === right.length && left.every(function (value, index) {
                return value === right[index];
            });
        }
        function updateHistoryButtons() {
            if (undoButton) undoButton.disabled = historyIndex <= 0;
            if (redoButton) redoButton.disabled = historyIndex >= history.length - 1;
        }
        function recordState(label) {
            if (restoringHistory) return;
            var state = snapshot();
            if (historyIndex >= 0 && sameState(history[historyIndex].state, state)) return;
            history = history.slice(0, historyIndex + 1);
            history.push({ state: state, label: label || t("Permission change") });
            historyIndex = history.length - 1;
            updateHistoryButtons();
        }
        function restoreState(index, actionLabel) {
            if (index < 0 || index >= history.length) return;
            restoringHistory = true;
            var boxes = arForm.querySelectorAll("input[type='checkbox'][data-ar-row]");
            boxes.forEach(function (box, boxIndex) {
                box.checked = history[index].state[boxIndex];
            });
            historyIndex = index;
            restoringHistory = false;
            refreshViewCount();
            updateHistoryButtons();
            if (historyStatus) historyStatus.textContent = t("{0}: {1}", actionLabel, history[index].label);
        }

        function refreshViewCount() {
            var checked = arForm.querySelectorAll("[data-ar-col='view']:checked").length;
            if (viewCountEl) viewCountEl.textContent = checked;
            if (emptyWarning) emptyWarning.hidden = checked !== 0;
        }

        arForm.addEventListener("change", function (event) {
            var box = event.target;
            if (box.type !== "checkbox") return;
            var moduleId = box.getAttribute("data-ar-row");
            if (!moduleId) return;

            // Any action implies view; clearing view clears the whole row.
            if (box.hasAttribute("data-ar-action") && box.checked) {
                var v = viewBox(moduleId);
                if (v) v.checked = true;
                ensureAncestors(moduleId);
            } else if (box.getAttribute("data-ar-col") === "view" && box.checked) {
                ensureAncestors(moduleId);
            } else if (box.getAttribute("data-ar-col") === "view" && !box.checked) {
                clearRow(moduleId);
                clearDescendants(moduleId);
            }

            refreshViewCount();
            recordState(t("Changed module access"));
        });

        var grantView = arForm.querySelector("[data-ar-check-column='view']");
        if (grantView) {
            grantView.addEventListener("click", function () {
                arForm.querySelectorAll("[data-ar-col='view']").forEach(function (b) {
                    if (!b.disabled) b.checked = true;
                });
                refreshViewCount();
                recordState(t("Granted view to all modules"));
            });
        }

        var clearAll = arForm.querySelector("[data-ar-clear-all]");
        if (clearAll) {
            clearAll.addEventListener("click", function () {
                arForm.querySelectorAll("input[type='checkbox']").forEach(function (b) {
                    if (!b.disabled) b.checked = false;
                });
                refreshViewCount();
                recordState(t("Cleared all module access"));
            });
        }

        if (undoButton) {
            undoButton.addEventListener("click", function () {
                if (historyIndex > 0) restoreState(historyIndex - 1, t("Undid"));
            });
        }
        if (redoButton) {
            redoButton.addEventListener("click", function () {
                if (historyIndex < history.length - 1) restoreState(historyIndex + 1, t("Redid"));
            });
        }
        arForm.addEventListener("keydown", function (event) {
            if (!(event.ctrlKey || event.metaKey) || event.key.toLowerCase() !== "z") return;
            event.preventDefault();
            if (event.shiftKey) {
                if (historyIndex < history.length - 1) restoreState(historyIndex + 1, t("Redid"));
            } else if (historyIndex > 0) {
                restoreState(historyIndex - 1, t("Undid"));
            }
        });

        refreshViewCount();
        recordState(t("Loaded saved access rights"));
    }

    // ---- Confirmation prompts ---------------------------------------------
    if (!document.documentElement.hasAttribute("data-ms-confirm-bound")) {
        document.documentElement.setAttribute("data-ms-confirm-bound", "");
        document.addEventListener("submit", function (event) {
            var button = event.submitter;
            if (!button) return;
            var message = button.getAttribute("data-ms-confirm");
            if (message && !window.confirm(message)) {
                event.preventDefault();
            }
        });
    }
})();
