// Add Employee page: derived department/grade, status-driven date fields,
// same-as-current address, repeatable rows, the login account card and a
// double-submit guard.
// Progressive enhancement only. Every rule is enforced again on the server.
(function () {
    "use strict";
    // dashboard.js re-runs page scripts after every smooth navigation.
    var form = document.querySelector("[data-add-employee-form]:not([data-add-employee-ready])");
    if (!form) return;
    form.dataset.addEmployeeReady = "true";

    // ---- Section navigation -------------------------------------------------
    // The dashboard scrolls inside .dashboard-main rather than the window. A
    // normal fragment link is therefore unreliable after smooth page swaps and
    // can leave the target hidden under the sticky top bar and section picker.
    var sectionNavigation = form.closest(".add-employee-modal") ? null : document.querySelector("[data-add-employee-section-nav]");
    var dashboardMain = document.querySelector(".dashboard-main");
    var reduceMotion = window.matchMedia("(prefers-reduced-motion: reduce)");

    function sectionFromHash(hash) {
        if (!hash || hash.charAt(0) !== "#") return null;
        try {
            return document.getElementById(decodeURIComponent(hash.slice(1)));
        } catch (_) {
            return null;
        }
    }

    function selectSectionLink(target) {
        if (!sectionNavigation || !target) return;
        sectionNavigation.querySelectorAll("a[href^='#']").forEach(function (link) {
            var current = sectionFromHash(link.hash) === target;
            link.classList.toggle("is-active", current);
            if (current) link.setAttribute("aria-current", "location");
            else link.removeAttribute("aria-current");
        });
    }

    function scrollToSection(target, smooth) {
        if (!target) return;
        selectSectionLink(target);

        if (!dashboardMain) {
            target.scrollIntoView({
                block: "start",
                behavior: smooth && !reduceMotion.matches ? "smooth" : "auto"
            });
            return;
        }

        var topbar = dashboardMain.querySelector(".dashboard-topbar");
        var topbarHeight = topbar ? topbar.getBoundingClientRect().height : 0;
        var navigationHeight = sectionNavigation ? sectionNavigation.getBoundingClientRect().height : 0;
        var destination = target.getBoundingClientRect().top
            - dashboardMain.getBoundingClientRect().top
            + dashboardMain.scrollTop
            - topbarHeight
            - navigationHeight
            - 18;

        dashboardMain.scrollTo({
            top: Math.max(0, destination),
            behavior: smooth && !reduceMotion.matches ? "smooth" : "auto"
        });
    }

    if (sectionNavigation && !sectionNavigation.hasAttribute("data-section-nav-ready")) {
        sectionNavigation.setAttribute("data-section-nav-ready", "true");
        sectionNavigation.addEventListener("click", function (event) {
            var link = event.target.closest("a[href^='#']");
            if (!link || !sectionNavigation.contains(link)) return;
            var target = sectionFromHash(link.hash);
            if (!target || !form.contains(target)) return;

            // Keep this a local UI action: do not let dashboard.js fetch or
            // replace the page, which would discard unsaved employee details.
            event.preventDefault();
            event.stopPropagation();
            window.history.replaceState(window.history.state, "", link.hash);
            scrollToSection(target, true);
        });

        var initialSection = sectionFromHash(window.location.hash);
        if (initialSection && form.contains(initialSection)) {
            window.requestAnimationFrame(function () {
                scrollToSection(initialSection, false);
            });
        }
    }

    // ---- Position -> department / grade / supervisors, filtered by branch --
    var branch = form.querySelector("[data-branch-select]");
    var position = form.querySelector("[data-position-select]");
    var department = form.querySelector("[data-derived-department]");
    var grade = form.querySelector("[data-derived-grade]");
    var supervisorSelect = form.querySelector("[data-add-employee-supervisor]");
    var supervisorLabelSpan = form.querySelector("[data-add-employee-supervisor-label]");
    var unassignedOption = supervisorSelect ? supervisorSelect.querySelector("[data-unassigned-option]") : null;
    var highestGradeLevel = supervisorSelect ? Number(supervisorSelect.dataset.highestGradeLevel || 0) : 0;

    function isGradeEligible(supGrade, posGrade) {
        return supGrade > posGrade || (supGrade === posGrade && supGrade >= highestGradeLevel);
    }

    var supervisorGroupCatalog = [];
    if (supervisorSelect) {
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
            supervisorGroupCatalog.push({
                element: grp,
                positionId: grp.dataset.positionId || "",
                gradeLevel: Number(grp.dataset.gradeLevel || 0),
                options: groupOptions
            });
        }
    }

    function syncSupervisors() {
        if (!position || !supervisorSelect) return;
        var previousValue = supervisorSelect.value;
        var posOption = position.options[position.selectedIndex];
        var hasPosition = Boolean(posOption && posOption.value && posOption.value !== "0");
        var posGrade = Number(posOption ? posOption.dataset.gradeLevel : 0);
        var reportsToPosId = (posOption && posOption.dataset.reportsToPositionId) || "";

        var hasReportsToMatch = false;
        if (hasPosition && reportsToPosId) {
            for (var i = 0; i < supervisorGroupCatalog.length; i++) {
                if (supervisorGroupCatalog[i].positionId === reportsToPosId && isGradeEligible(supervisorGroupCatalog[i].gradeLevel, posGrade)) {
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
        for (var g = 0; g < supervisorGroupCatalog.length; g++) {
            var entry = supervisorGroupCatalog[g];
            var eligible = !hasPosition
                || ((!reportsToPosId || entry.positionId === reportsToPosId) && isGradeEligible(entry.gradeLevel, posGrade));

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

        if (unassignedOption) unassignedOption.textContent = hasReportsToMatch ? "Select supervisor" : "No supervisor assigned";
        if (supervisorLabelSpan) supervisorLabelSpan.textContent = hasReportsToMatch ? "Supervisor *" : "Supervisor";
        supervisorSelect.required = hasReportsToMatch;
        supervisorSelect.setAttribute("aria-required", String(hasReportsToMatch));
        supervisorSelect.value = valueStillEligible ? previousValue : "";
    }

    function syncPosition() {
        if (!position) return;
        var branchId = branch ? branch.value : "";
        Array.prototype.forEach.call(position.options, function (option) {
            if (!option.value || option.value === "0") return;
            var owner = option.dataset.branchId;
            var mismatch = Boolean(owner) && branchId !== "0" && branchId !== "" && owner !== branchId;
            option.hidden = mismatch;
            option.disabled = mismatch;
        });
        var selected = position.options[position.selectedIndex];
        if (selected && selected.disabled) {
            position.value = "0";
            selected = position.options[position.selectedIndex];
        }
        if (department) department.value = selected && selected.dataset.department ? selected.dataset.department : "";
        if (grade) grade.value = selected && selected.dataset.grade ? selected.dataset.grade : "";
        syncSupervisors();
    }
    if (branch) branch.addEventListener("change", syncPosition);
    if (position) position.addEventListener("change", syncPosition);
    syncPosition();

    // ---- Status -> probation end / confirmation date -----------------------
    var status = form.querySelector("[data-status-select]");
    function syncStatus() {
        if (!status) return;
        var option = status.options[status.selectedIndex];
        var code = option ? option.dataset.statusCode || "" : "";
        form.querySelectorAll("[data-status-field]").forEach(function (field) {
            var visible = field.dataset.statusField === code;
            field.hidden = !visible;
            var input = field.querySelector("input");
            // The server ignores the date that does not apply to the chosen status.
            if (input) input.required = visible;
        });
    }
    if (status) status.addEventListener("change", syncStatus);
    syncStatus();

    // ---- Permanent address same as current ---------------------------------
    var same = form.querySelector("[data-same-address]");
    var current = form.querySelector("[data-current-address]");
    var permanent = form.querySelector("[data-permanent-address]");
    function syncAddress() {
        if (!same || !permanent) return;
        permanent.readOnly = same.checked;
        if (same.checked && current) permanent.value = current.value;
    }
    if (same) same.addEventListener("change", syncAddress);
    if (current) current.addEventListener("input", function () { if (same && same.checked) syncAddress(); });
    syncAddress();

    // ---- Repeatable rows ----------------------------------------------------
    var namePattern = /Input\.(\w+)\[(\d+|__index__)\]/;
    var idPattern = /Input_(\w+?)_(\d+|__index__)__/;

    function rowsOf(list) {
        return list.querySelectorAll("[data-repeat-rows] > [data-repeat-row]");
    }

    function ensurePrimary(list) {
        var radios = list.querySelectorAll("[data-primary-radio]");
        if (!radios.length) return;
        var checked = Array.prototype.some.call(radios, function (radio) { return radio.checked; });
        if (!checked) radios[0].checked = true;
    }

    function reindex(list) {
        var rows = rowsOf(list);
        var min = parseInt(list.dataset.repeatMin || "0", 10);
        Array.prototype.forEach.call(rows, function (row, index) {
            row.querySelectorAll("[name]").forEach(function (field) {
                if (field.hasAttribute("data-primary-radio")) { field.value = String(index); return; }
                field.name = field.name.replace(namePattern, "Input.$1[" + index + "]");
            });
            row.querySelectorAll("[id]").forEach(function (field) {
                field.id = field.id.replace(idPattern, "Input_$1_" + index + "__");
            });
            row.querySelectorAll("[for]").forEach(function (label) {
                label.htmlFor = label.htmlFor.replace(idPattern, "Input_$1_" + index + "__");
            });
            row.querySelectorAll("[data-valmsg-for]").forEach(function (message) {
                message.setAttribute("data-valmsg-for", message.getAttribute("data-valmsg-for").replace(namePattern, "Input.$1[" + index + "]"));
            });
            var number = row.querySelector("[data-row-number]");
            if (number) number.textContent = String(index + 1);
            var remove = row.querySelector("[data-repeat-remove]");
            if (remove) {
                remove.setAttribute("aria-label", (remove.dataset.removeLabel || t("Remove row")) + " " + (index + 1));
                remove.disabled = rows.length <= min;
            }
        });
        var max = parseInt(list.dataset.repeatMax || "30", 10);
        var count = list.querySelector("[data-repeat-count]");
        if (count) count.textContent = t("{0} added", rows.length);
        var add = list.querySelector("[data-repeat-add]");
        if (add) add.disabled = rows.length >= max;
        ensurePrimary(list);
    }

    form.querySelectorAll("[data-repeat-list]").forEach(function (list) {
        var container = list.querySelector("[data-repeat-rows]");
        var template = list.querySelector("template[data-repeat-template]");
        var add = list.querySelector("[data-repeat-add]");
        var status = list.querySelector("[data-repeat-status]");
        var statusTimer;
        function announce(message, removed) {
            if (!status) return;
            clearTimeout(statusTimer);
            status.toggleAttribute("data-removed", Boolean(removed));
            status.textContent = message;
            statusTimer = setTimeout(function () {
                status.removeAttribute("data-removed");
                status.textContent = "";
            }, 2000);
        }
        if (add && container && template) {
            add.addEventListener("click", function () {
                var max = parseInt(list.dataset.repeatMax || "30", 10);
                if (rowsOf(list).length >= max) return;
                var fragment = template.content.cloneNode(true);
                var row = fragment.querySelector("[data-repeat-row]");
                if (row) row.classList.add("add-employee-row-enter");
                container.appendChild(fragment);
                reindex(list);
                announce(t("Row added"));
                form.dispatchEvent(new Event("employee-rows-change"));
                var first = row && row.querySelector("input:not([data-primary-radio]), select, textarea");
                if (first) first.focus();
            });
        }
        list.addEventListener("click", function (event) {
            var remove = event.target.closest("[data-repeat-remove]");
            if (!remove || !list.contains(remove)) return;
            var min = parseInt(list.dataset.repeatMin || "0", 10);
            if (rowsOf(list).length <= min) return;
            var row = remove.closest("[data-repeat-row]");
            if (!row) return;
            function removeRow() {
                row.remove();
                reindex(list);
                announce(t("Removed"), true);
                form.dispatchEvent(new Event("employee-rows-change"));
                if (add) add.focus();
            }
            if (!form.closest(".add-employee-modal")) {
                removeRow();
                return;
            }
            var confirmation = row.querySelector("[data-repeat-confirm]");
            if (confirmation) {
                confirmation.querySelector("button").focus();
                return;
            }
            confirmation = document.createElement("div");
            confirmation.className = "employee-repeat-confirm";
            confirmation.setAttribute("data-repeat-confirm", "");
            var question = document.createElement("span");
            question.textContent = t("Remove this entry?");
            var cancel = document.createElement("button");
            cancel.type = "button";
            cancel.textContent = t("Cancel");
            cancel.addEventListener("click", function () { confirmation.remove(); remove.focus(); });
            var confirm = document.createElement("button");
            confirm.type = "button";
            confirm.textContent = t("Remove");
            confirm.addEventListener("click", removeRow);
            confirmation.append(question, cancel, confirm);
            row.querySelector("header").after(confirmation);
            cancel.focus();
        });
        reindex(list);
    });

    // ---- Duplicate-identity acknowledgement --------------------------------
    // The server only honours the acknowledgement for the identity it was issued
    // for. Mirror that here: editing the identity clears and hides the warning.
    var identityInputs = Array.prototype.slice.call(form.querySelectorAll("[data-identity-input]"));
    var acknowledgement = form.querySelector("[data-duplicate-ack]");
    if (identityInputs.length > 0 && acknowledgement) {
        var originals = identityInputs.map(function (el) { return el.value.trim().toUpperCase(); });
        identityInputs.forEach(function (input) {
            input.addEventListener("input", function () {
                var changed = identityInputs.some(function (el, idx) {
                    return el.value.trim().toUpperCase() !== originals[idx];
                });
                acknowledgement.hidden = changed;
                var box = acknowledgement.querySelector("input[type=checkbox]");
                var token = acknowledgement.querySelector("[data-duplicate-ack-token]");
                if (changed) {
                    if (box) box.checked = false;
                    if (token) { token.dataset.issued = token.dataset.issued || token.value; token.value = ""; }
                } else if (token && token.dataset.issued) {
                    token.value = token.dataset.issued; // back to the acknowledged identity; box stays unticked
                }
            });
        });
    }

    // ---- Login account card ---------------------------------------------------
    // Add Employee now always creates a login. The optional toggle is retained in
    // this script for compatibility with older/embedded forms.
    var loginToggle = form.querySelector("[data-login-toggle]");
    var loginCard = form.querySelector("[data-login-account]");
    var joinDate = form.querySelector("input[name='Input.Employment.DateOfJoining']");
    var joinWarning = loginCard ? loginCard.querySelector("[data-join-warning]") : null;
    var joinWarningText = loginCard ? loginCard.querySelector("[data-join-warning-text]") : null;
    var months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    function syncJoinWarning(enabled) {
        if (!joinWarning || !joinWarningText) return;
        var value = joinDate ? joinDate.value : "";
        var parts = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value || "");
        var show = false;
        if (enabled && parts) {
            var now = new Date();
            var today = now.getFullYear() * 10000 + (now.getMonth() + 1) * 100 + now.getDate();
            var joined = parseInt(parts[1], 10) * 10000 + parseInt(parts[2], 10) * 100 + parseInt(parts[3], 10);
            if (joined > today) {
                show = true;
                joinWarningText.textContent = t("The login will work before the join date ({0}).", parts[3] + " " + months[parseInt(parts[2], 10) - 1] + " " + parts[1]);
            }
        }
        joinWarning.hidden = !show;
    }

    function syncLogin() {
        if (!loginCard) return;
        var enabled = loginToggle ? loginToggle.checked : true;
        loginCard.querySelectorAll("[data-login-field]").forEach(function (field) {
            if (field.hasAttribute("data-join-warning")) return;
            field.hidden = !enabled;
        });
        loginCard.querySelectorAll("[data-login-input]").forEach(function (input) {
            input.disabled = !enabled;
            input.required = enabled;
        });
        syncJoinWarning(enabled);
    }
    if (loginToggle) loginToggle.addEventListener("change", syncLogin);
    ["input", "change"].forEach(function (type) {
        if (joinDate) joinDate.addEventListener(type, function () { syncJoinWarning(loginToggle ? loginToggle.checked : true); });
    });
    syncLogin();

    // ---- Double-submit guard -----------------------------------------------
    // dashboard.js disables the submitter on the fetch path; the server also
    // rejects a reused one-time submission token.
    var submit = form.querySelector("[data-add-employee-submit]");
    form.addEventListener("submit", function (event) {
        if (form.dataset.smoothSubmitting === "true" || form.dataset.addEmployeeSubmitting === "true") {
            event.preventDefault();
            return;
        }
        if (!window.fetch) {
            form.dataset.addEmployeeSubmitting = "true";
            window.setTimeout(function () { if (submit) submit.disabled = true; }, 0);
        }
    });
})();
