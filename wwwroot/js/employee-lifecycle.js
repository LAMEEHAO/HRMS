// Employee lifecycle page: surface date rules before submission. The server
// enforces the same rules independently.
(function () {
    "use strict";

    var form = document.querySelector("[data-employee-lifecycle-form]:not([data-lifecycle-ready])");
    if (!form) return;
    form.dataset.lifecycleReady = "true";

    var today = form.dataset.today || "";

    function formatDate(value) {
        if (!value) return "the last working date";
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
                guidanceText.textContent = "Save the notice period now. Complete Employee Exit becomes available on "
                    + formatDate(selectedDate) + ". To complete the exit today, select today only if it is the employee's actual last day.";
            } else if (!selectedDate && guidanceText) {
                guidanceText.textContent = "Select the employee's actual last working date before completing the exit.";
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
                guidanceText.textContent = "Choose an effective date before reactivating this employee.";
            } else if (beforeEarliest) {
                guidanceText.textContent = "The selected date overlaps the previous employment period. The earliest valid reactivation date is "
                    + formatDate(earliest) + ".";
            } else if (future) {
                guidanceText.textContent = earliest > today
                    ? "The earliest valid date is " + formatDate(earliest) + ". Reactivation will be available on that date."
                    : "A reactivation cannot be future-dated. Choose today or an earlier valid date.";
            } else {
                guidanceText.textContent = "The employee will return to active employment from " + formatDate(selectedDate) + ".";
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

        function syncSupervisors() {
            var posOption = positionSelect.options[positionSelect.selectedIndex];
            var posGrade = Number(posOption ? posOption.dataset.gradeLevel : 0);
            var reportsToPosId = (posOption && posOption.dataset.reportsToPositionId) || "";

            var groups = supervisorSelect.querySelectorAll("optgroup");
            var hasReportsToMatch = false;
            if (reportsToPosId) {
                for (var i = 0; i < groups.length; i++) {
                    if (groups[i].dataset.positionId === reportsToPosId) {
                        hasReportsToMatch = true;
                        break;
                    }
                }
            }

            for (var g = 0; g < groups.length; g++) {
                var group = groups[g];
                var groupGrade = Number(group.dataset.gradeLevel || 0);
                var eligible = hasReportsToMatch
                    ? group.dataset.positionId === reportsToPosId
                    : groupGrade >= posGrade;

                group.hidden = !eligible;
                group.disabled = !eligible;
                var opts = group.querySelectorAll("option");
                for (var o = 0; o < opts.length; o++) {
                    opts[o].hidden = !eligible;
                    opts[o].disabled = !eligible;
                }
            }

            var canBeLeader = !reportsToPosId && (!hasOtherLeader || posGrade >= leaderGradeLevel);
            if (leaderOption) {
                leaderOption.textContent = canBeLeader
                    ? "Company leader (one per company)"
                    : "Select supervisor…";
            }
            if (labelSpan) {
                labelSpan.textContent = canBeLeader
                    ? "Supervisor (blank only for the company leader)"
                    : "Supervisor *";
            }
            supervisorSelect.required = !canBeLeader;

            var selectedOpt = supervisorSelect.options[supervisorSelect.selectedIndex];
            if (selectedOpt && selectedOpt.disabled) {
                supervisorSelect.value = "";
            }
        }

        positionSelect.addEventListener("change", syncSupervisors);
        syncSupervisors();
    }

    if (form.dataset.workflow === "assignment" || form.dataset.workflow === "reactivate") setupSupervisorFilter();
    if (form.dataset.workflow === "exit") setupExit();
    if (form.dataset.workflow === "reactivate") setupReactivation();
})();
