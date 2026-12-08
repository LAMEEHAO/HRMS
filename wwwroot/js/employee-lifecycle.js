// Employee lifecycle page: surface date rules before submission. The server
// enforces the same rules independently.
(function () {
    "use strict";

    const t = window.t ?? ((message, ...args) => message.replace(/\{(\d+)\}/g, (match, index) => args[index] ?? match));

    const picker = document.querySelector("[data-assignment-picker]:not([data-picker-ready])");
    if (picker) {
        picker.dataset.pickerReady = "true";
        const menu = picker.querySelector("details");
        const select = picker.querySelector("select");
        const nativeLabel = picker.querySelector("[data-assignment-native]");
        const search = menu.querySelector("input");
        const options = [...menu.querySelectorAll("[data-assignment-pick]")];
        const openEmployee = picker.querySelector("button:not([type])");
        nativeLabel.hidden = true;
        menu.hidden = false;
        openEmployee.disabled = !select.value;
        menu.addEventListener("toggle", () => {
            if (menu.open) search.focus();
        });
        search.addEventListener("input", () => {
            const query = search.value.trim().toLocaleLowerCase();
            options.forEach(option => { option.hidden = !option.textContent.toLocaleLowerCase().includes(query); });
            menu.querySelector("[data-assignment-no-results]").hidden = options.some(option => !option.hidden);
        });
        menu.addEventListener("click", event => {
            const option = event.target.closest("[data-assignment-pick]");
            if (!option) return;
            select.value = option.dataset.assignmentPick;
            openEmployee.disabled = false;
            menu.querySelector("[data-assignment-picked]").textContent = option.dataset.name;
            menu.querySelector("[data-assignment-picked-id]").textContent = option.dataset.number;
            const avatar = menu.querySelector("[data-assignment-picked-avatar]");
            avatar.textContent = option.querySelector(".assignment-initials").textContent;
            avatar.hidden = false;
            options.forEach(item => item.setAttribute("aria-pressed", String(item === option)));
            menu.open = false;
            menu.querySelector("summary").focus();
        });
        picker.addEventListener("keydown", event => {
            if (!menu.open) return;
            if (event.key === "Escape") {
                event.preventDefault();
                menu.open = false;
                menu.querySelector("summary").focus();
                return;
            }
            if (event.target === search && event.key === "Enter") {
                event.preventDefault();
                options.find(option => !option.hidden)?.click();
                return;
            }
            if (event.key !== "ArrowDown" && event.key !== "ArrowUp") return;
            const visible = [search, ...options.filter(option => !option.hidden)];
            const index = visible.indexOf(event.target);
            if (index === -1) return;
            event.preventDefault();
            const next = index + (event.key === "ArrowDown" ? 1 : -1);
            visible[Math.max(0, Math.min(next, visible.length - 1))].focus();
        });
        const pickerEvents = new AbortController();
        document.addEventListener("click", event => {
            if (!picker.contains(event.target)) menu.open = false;
        }, { signal: pickerEvents.signal });
        document.addEventListener("hrms:page-ready", () => {
            if (!picker.isConnected) pickerEvents.abort();
        }, { signal: pickerEvents.signal });
    }

    var form = document.querySelector("[data-employee-lifecycle-form]:not([data-lifecycle-ready])");
    if (!form) return;
    form.dataset.lifecycleReady = "true";

    var today = form.dataset.today || "";

    function formatDate(value) {
        if (!value) return t("the last working date");
        var parts = value.split("-");
        if (parts.length !== 3) return value;
        var date = new Date(Number(parts[0]), Number(parts[1]) - 1, Number(parts[2]));
        return new Intl.DateTimeFormat(undefined, {
            day: "2-digit",
            month: "short",
            year: "numeric"
        }).format(date);
    }

    function setupExit() {
        var lastWorkingDate = form.querySelector("[data-last-working-date]");
        var finalizeButton = form.querySelector("[data-finalize-exit]");
        var guidance = form.querySelector("[data-finalize-guidance]");
        var guidanceText = form.querySelector("[data-finalize-guidance-text]");
        if (!lastWorkingDate || !finalizeButton || !today) return;

        function syncFinalizeAvailability() {
            var selectedDate = lastWorkingDate.value;
            var future = Boolean(selectedDate) && selectedDate > today;
            var canComplete = Boolean(selectedDate) && !future;
            finalizeButton.disabled = !canComplete;
            finalizeButton.setAttribute("aria-disabled", canComplete ? "false" : "true");

            if (guidance) guidance.hidden = canComplete;
            if (future && guidanceText) {
                guidanceText.textContent = t("Save the notice period now. Complete Employee Exit becomes available on {0}. To complete the exit today, select today only if it is the employee's actual last day.", formatDate(selectedDate));
            } else if (!selectedDate && guidanceText) {
                guidanceText.textContent = t("Select the employee's actual last working date before completing the exit.");
            }
        }

        lastWorkingDate.addEventListener("input", syncFinalizeAvailability);
        lastWorkingDate.addEventListener("change", syncFinalizeAvailability);
        syncFinalizeAvailability();
    }

    function setupReactivation() {
        var effectiveDate = form.querySelector("[data-reactivation-effective-date]");
        var reactivateButton = form.querySelector("[data-reactivate-employee]");
        var guidance = form.querySelector("[data-reactivation-guidance]");
        var guidanceText = form.querySelector("[data-reactivation-guidance-text]");
        var earliest = form.dataset.earliestReactivation || "";
        if (!effectiveDate || !reactivateButton || !today) return;

        function syncReactivationAvailability() {
            var selectedDate = effectiveDate.value;
            var beforeEarliest = Boolean(selectedDate && earliest) && selectedDate < earliest;
            var future = Boolean(selectedDate) && selectedDate > today;
            var canReactivate = Boolean(selectedDate) && !beforeEarliest && !future;

            reactivateButton.disabled = !canReactivate;
            reactivateButton.setAttribute("aria-disabled", canReactivate ? "false" : "true");

            if (!guidanceText) return;
            if (!selectedDate) {
                guidanceText.textContent = t("Choose an effective date before reactivating this employee.");
            } else if (beforeEarliest) {
                guidanceText.textContent = t("The earliest valid reactivation date is {0}.", formatDate(earliest));
            } else if (future) {
                guidanceText.textContent = t("Return on or after {0} and select this date again to complete reactivation.", formatDate(selectedDate));
            } else {
                guidanceText.textContent = t("The employee will return to active employment from {0}.", formatDate(selectedDate));
            }

            if (guidance) guidance.dataset.valid = canReactivate ? "true" : "false";
        }

        effectiveDate.addEventListener("input", syncReactivationAvailability);
        effectiveDate.addEventListener("change", syncReactivationAvailability);
        syncReactivationAvailability();
    }

    function setupSupervisorFilter() {
        var positionSelect = form.querySelector("[data-lifecycle-position]");
        var supervisorSelect = form.querySelector("[data-lifecycle-supervisor]");
        if (!positionSelect || !supervisorSelect) return;

        var labelSpan = form.querySelector("[data-lifecycle-supervisor-label]");
        var guidance = form.querySelector("[data-lifecycle-supervisor-guidance]");
        var canReplaceLeader = form.dataset.workflow === "assignment";
        var leaderOption = supervisorSelect.querySelector("[data-company-leader-option]");
        var hasOtherLeader = supervisorSelect.dataset.hasOtherLeader === "true";
        var leaderGradeLevel = Number(supervisorSelect.dataset.leaderGradeLevel || 0);
        var highestGradeLevel = Number(supervisorSelect.dataset.highestGradeLevel || 0);
        var leaderLabel = supervisorSelect.dataset.leaderLabel || "";

        function isGradeEligible(supGrade, posGrade) {
            return supGrade > posGrade || (supGrade === posGrade && supGrade >= highestGradeLevel);
        }

        // Snapshot optgroups once so ineligible groups can be cleanly removed from and
        // re-attached to the <select>, avoiding browser differences with <optgroup hidden>.
        var groupCatalog = [];
        var initialGroups = supervisorSelect.querySelectorAll("optgroup");
        for (var i = 0; i < initialGroups.length; i++) {
            var grp = initialGroups[i];
            grp.hidden = false;
            grp.disabled = false;
            var groupOptions = [];
            var rawOpts = grp.querySelectorAll("option");
            for (var j = 0; j < rawOpts.length; j++) {
                rawOpts[j].hidden = false;
                rawOpts[j].disabled = false;
                groupOptions.push(rawOpts[j]);
            }
            groupCatalog.push({
                element: grp,
                positionId: grp.dataset.positionId || "",
                gradeLevel: Number(grp.dataset.gradeLevel || 0),
                options: groupOptions
            });
        }

        function syncSupervisors() {
            var previousValue = supervisorSelect.value;
            var posOption = positionSelect.options[positionSelect.selectedIndex];
            var posGrade = Number(posOption ? posOption.dataset.gradeLevel : 0);
            var reportsToPosId = (posOption && posOption.dataset.reportsToPositionId) || "";

            var currentGroups = supervisorSelect.querySelectorAll("optgroup");
            for (var r = 0; r < currentGroups.length; r++) {
                supervisorSelect.removeChild(currentGroups[r]);
            }

            var eligibleOptions = [];
            for (var g = 0; g < groupCatalog.length; g++) {
                var entry = groupCatalog[g];
                var eligible = (!reportsToPosId || entry.positionId === reportsToPosId)
                    && isGradeEligible(entry.gradeLevel, posGrade);

                if (!eligible) continue;

                entry.element.hidden = false;
                entry.element.disabled = false;
                for (var o = 0; o < entry.options.length; o++) {
                    entry.options[o].hidden = false;
                    entry.options[o].disabled = false;
                    eligibleOptions.push(entry.options[o]);
                }
                supervisorSelect.appendChild(entry.element);
            }

            var canBeLeader = !reportsToPosId && (!hasOtherLeader || (canReplaceLeader && posGrade >= leaderGradeLevel));
            if (leaderOption) {
                leaderOption.textContent = canBeLeader
                    ? (leaderLabel ? t("Company leader (no supervisor — replaces {0} as top leader)", leaderLabel) : t("Company leader (one per company)"))
                    : t("Select supervisor…");
            }
            if (labelSpan) {
                labelSpan.textContent = canBeLeader
                    ? t(form.dataset.workflow === "assignment" ? "Supervisor" : "Supervisor (blank only for the company leader)")
                    : t("Supervisor *");
            }
            supervisorSelect.required = !canBeLeader;
            if (eligibleOptions.some(option => option.value === previousValue)) {
                supervisorSelect.value = previousValue;
            } else {
                supervisorSelect.value = !canBeLeader && eligibleOptions.length === 1 ? eligibleOptions[0].value : "";
            }

            if (!guidance) return;
            var reportingPosition = posOption?.dataset.reportsToPositionName;
            if (!canBeLeader && eligibleOptions.length === 0) {
                guidance.textContent = reportingPosition
                    ? t("No eligible supervisor holds the required position: {0}.", reportingPosition)
                    : t("No eligible supervisor is available for this position.");
            } else if (reportingPosition) {
                guidance.textContent = t("Required supervisor position: {0}.", reportingPosition);
            } else {
                guidance.textContent = "";
            }
        }

        positionSelect.addEventListener("change", syncSupervisors);
        syncSupervisors();
    }

    const reviewButton = form.querySelector("[data-assignment-review] button");
    if (reviewButton) {
        const reviewPreference = form.dataset.workflow === "assignment" ? "hrms.assignment.review.expanded" : "hrms.exit.review.expanded";

        function setReviewExpanded(expanded) {
            reviewButton.setAttribute("aria-expanded", String(expanded));
        }

        try {
            setReviewExpanded(sessionStorage.getItem(reviewPreference) !== "false");
        } catch {
            // The review starts open when session storage is unavailable.
        }
        reviewButton.addEventListener("click", () => {
            const expanded = reviewButton.getAttribute("aria-expanded") !== "true";
            setReviewExpanded(expanded);
            try { sessionStorage.setItem(reviewPreference, String(expanded)); } catch { /* Optional preference. */ }
        });
    }

    const remarks = form.elements["Input.Remarks"];
    const counter = form.querySelector("[data-assignment-counter]");
    if (remarks && counter) {
        const updateCounter = () => { counter.textContent = remarks.value.length + " / " + remarks.maxLength; };
        remarks.addEventListener("input", updateCounter);
        updateCounter();
    }

    function setupAssignmentPreview() {
        const fields = [
            ["BranchId", "Branch", form.dataset.currentBranch, form.dataset.currentBranchLabel],
            ["PositionId", "Position", form.dataset.currentPosition, form.dataset.currentPositionLabel],
            ["SuperiorId", "Supervisor", form.dataset.currentSupervisor ?? "", form.dataset.currentSupervisorLabel],
            ["EffectiveDate", "Effective date", today, form.dataset.currentDate ? formatDate(form.dataset.currentDate) : formatDate(today)],
            ["ReasonId", "Reason", "", ""],
            ["Remarks", "Remarks", "", ""]
        ];
        const preview = form.querySelector("[data-assignment-preview]");
        const differences = form.querySelector("[data-assignment-differences]");
        const save = form.querySelector("[data-assignment-save]");
        const confirm = form.querySelector('input[type="checkbox"][name="Input.AcknowledgeWarning"]');
        const warning = form.querySelector("[data-assignment-headcount]");

        const review = form.querySelector("[data-assignment-review]");
        const confirmRow = confirm.closest(".assignment-confirm");
        const confirmError = confirmRow.querySelector("[role=alert]");
        let exceedsLimit = false;
        let reviewedPosition;

        function clearConfirmationError() {
            confirmError.hidden = true;
            confirm.removeAttribute("aria-invalid");
            confirm.removeAttribute("aria-describedby");
        }

        function showConfirmationError() {
            confirmError.hidden = false;
            confirm.setAttribute("aria-invalid", "true");
            confirm.setAttribute("aria-describedby", confirmError.id);
            confirm.focus();
        }

        function refreshPreview() {
            const changes = [];
            fields.forEach(([name, label, baseline, current]) => {
                const input = form.elements["Input." + name];
                const field = input.closest("label");
                const value = input === remarks ? input.value.trim() : input.value;
                const changed = value !== baseline;
                field.classList.toggle("assignment-changed", changed);
                field.querySelector(".assignment-changed-pill").hidden = !changed;
                if (!changed) return;
                const next = input.type === "date" && value ? formatDate(value)
                    : input.selectedOptions?.[0]?.textContent.trim() ?? value;
                changes.push([t(label), current || "—", next || "—"]);
            });
            const changed = changes.length > 0;
            differences.replaceChildren(...changes.map(([label, current, next]) => {
                const row = document.createElement("div");
                const term = document.createElement("dt");
                const value = document.createElement("dd");
                const previous = document.createElement("del");
                const arrow = document.createElement("span");
                const updated = document.createElement("strong");
                term.textContent = label;
                previous.textContent = current;
                arrow.textContent = "→";
                updated.textContent = next;
                value.append(previous, arrow, updated);
                row.append(term, value);
                return row;
            }));
            preview.hidden = changes.length === 0;
            const position = form.querySelector("[data-lifecycle-position]").selectedOptions[0];
            exceedsLimit = Boolean(position?.dataset.headcountLimit && Number(position.dataset.headcount) + 1 > Number(position.dataset.headcountLimit));
            if (reviewedPosition !== undefined && reviewedPosition !== position?.value) confirm.checked = false;
            reviewedPosition = position?.value;
            confirmRow.hidden = !exceedsLimit;
            confirm.disabled = !exceedsLimit;
            warning.hidden = !exceedsLimit;
            review.classList.toggle("assignment-warning", exceedsLimit);
            review.querySelector("[data-review-warning]").hidden = !exceedsLimit;
            review.querySelector("[data-review-normal]").hidden = exceedsLimit;

            save.disabled = !changed;
            save.setAttribute("aria-disabled", String(!changed || (exceedsLimit && !confirm.checked)));
            save.parentElement.tabIndex = changed ? -1 : 0;
            save.parentElement.title = !changed ? t("Change an assignment field to continue.")
                : exceedsLimit && !confirm.checked ? t("Acknowledge the headcount warning before saving.") : "";
            save.title = save.parentElement.title;
            if (!exceedsLimit || confirm.checked || !changed) clearConfirmationError();
        }

        fields.forEach(([name]) => {
            const label = form.elements["Input." + name].closest("label").firstElementChild;
            const pill = document.createElement("span");
            pill.className = "assignment-changed-pill";
            pill.textContent = t("Changed");
            pill.hidden = true;
            label.append(pill);
        });

        // Keep the confirmation gate while allowing an attempted save to explain it.
        save.addEventListener("click", event => {
            if (!exceedsLimit || confirm.checked) return;
            event.preventDefault();
            showConfirmationError();
        });
        form.addEventListener("submit", event => {
            if (!save.disabled && (!exceedsLimit || confirm.checked)) return;
            event.preventDefault();
            event.stopImmediatePropagation();
            if (!save.disabled) showConfirmationError();
        }, true);

        form.addEventListener("input", refreshPreview);
        form.addEventListener("change", refreshPreview);
        refreshPreview();
    }

    if (form.dataset.workflow === "assignment" || form.dataset.workflow === "reactivate") setupSupervisorFilter();
    if (form.dataset.workflow === "assignment") setupAssignmentPreview();
    if (form.dataset.workflow === "exit") setupExit();
    if (form.dataset.workflow === "reactivate") setupReactivation();
})();
