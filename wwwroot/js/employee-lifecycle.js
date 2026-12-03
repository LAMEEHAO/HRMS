// Employee lifecycle page: surface date rules before submission. The server
// enforces the same rules independently.
(function () {
    "use strict";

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
                guidanceText.textContent = t("The selected date overlaps the previous employment period. The earliest valid reactivation date is {0}.", formatDate(earliest));
            } else if (future) {
                guidanceText.textContent = earliest > today
                    ? t("The earliest valid date is {0}. Reactivation will be available on that date.", formatDate(earliest))
                    : t("A reactivation cannot be future-dated. Choose today or an earlier valid date.");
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

            var hasReportsToMatch = false;
            if (reportsToPosId) {
                for (var i = 0; i < groupCatalog.length; i++) {
                    if (groupCatalog[i].positionId === reportsToPosId && isGradeEligible(groupCatalog[i].gradeLevel, posGrade)) {
                        hasReportsToMatch = true;
                        break;
                    }
                }
            }

            var currentGroups = supervisorSelect.querySelectorAll("optgroup");
            for (var r = 0; r < currentGroups.length; r++) {
                supervisorSelect.removeChild(currentGroups[r]);
            }

            var valueStillEligible = false;
            for (var g = 0; g < groupCatalog.length; g++) {
                var entry = groupCatalog[g];
                var eligible = hasReportsToMatch
                    ? entry.positionId === reportsToPosId
                    : isGradeEligible(entry.gradeLevel, posGrade);

                if (!eligible) continue;

                entry.element.hidden = false;
                entry.element.disabled = false;
                for (var o = 0; o < entry.options.length; o++) {
                    entry.options[o].hidden = false;
                    entry.options[o].disabled = false;
                    if (previousValue && entry.options[o].value === previousValue) {
                        valueStillEligible = true;
                    }
                }
                supervisorSelect.appendChild(entry.element);
            }

            var canBeLeader = !reportsToPosId && (!hasOtherLeader || posGrade >= leaderGradeLevel);
            if (leaderOption) {
                leaderOption.textContent = canBeLeader
                    ? (leaderLabel ? t("Company leader (no supervisor — replaces {0} as top leader)", leaderLabel) : t("Company leader (one per company)"))
                    : t("Select supervisor…");
            }
            if (labelSpan) {
                labelSpan.textContent = canBeLeader
                    ? t("Supervisor (blank only for the company leader)")
                    : t("Supervisor *");
            }
            supervisorSelect.required = !canBeLeader;
            supervisorSelect.value = valueStillEligible ? previousValue : "";
        }

        positionSelect.addEventListener("change", syncSupervisors);
        syncSupervisors();
    }

    if (form.dataset.workflow === "assignment" || form.dataset.workflow === "reactivate") setupSupervisorFilter();
    if (form.dataset.workflow === "exit") setupExit();
    if (form.dataset.workflow === "reactivate") setupReactivation();
})();
