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

    // ---- Position -> department / grade, filtered by branch ----------------
    var branch = form.querySelector("[data-branch-select]");
    var position = form.querySelector("[data-position-select]");
    var department = form.querySelector("[data-derived-department]");
    var grade = form.querySelector("[data-derived-grade]");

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
            if (remove) remove.setAttribute("aria-label", (remove.dataset.removeLabel || "Remove row") + " " + (index + 1));
        });
        var max = parseInt(list.dataset.repeatMax || "30", 10);
        var add = list.querySelector("[data-repeat-add]");
        if (add) add.disabled = rows.length >= max;
        ensurePrimary(list);
    }

    function announce(list, message) {
        var region = list.querySelector("[data-repeat-status]");
        if (region) region.textContent = message;
    }

    form.querySelectorAll("[data-repeat-list]").forEach(function (list) {
        var container = list.querySelector("[data-repeat-rows]");
        var template = list.querySelector("template[data-repeat-template]");
        var add = list.querySelector("[data-repeat-add]");
        if (add && container && template) {
            add.addEventListener("click", function () {
                var max = parseInt(list.dataset.repeatMax || "30", 10);
                if (rowsOf(list).length >= max) return;
                var fragment = template.content.cloneNode(true);
                var row = fragment.querySelector("[data-repeat-row]");
                container.appendChild(fragment);
                reindex(list);
                announce(list, "Row added");
                var first = row && row.querySelector("input, select, textarea");
                if (first) first.focus();
            });
        }
        list.addEventListener("click", function (event) {
            var remove = event.target.closest("[data-repeat-remove]");
            if (!remove || !list.contains(remove)) return;
            var row = remove.closest("[data-repeat-row]");
            if (!row) return;
            row.remove();
            reindex(list);
            announce(list, "Row removed");
            if (add) add.focus();
        });
        reindex(list);
    });

    // ---- Duplicate-identity acknowledgement --------------------------------
    // The server only honours the acknowledgement for the identity it was issued
    // for. Mirror that here: editing the identity clears and hides the warning.
    var identity = form.querySelector("[data-identity-input]");
    var acknowledgement = form.querySelector("[data-duplicate-ack]");
    if (identity && acknowledgement) {
        var original = identity.value;
        identity.addEventListener("input", function () {
            var changed = identity.value.trim().toUpperCase() !== original.trim().toUpperCase();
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
    }

    // ---- Login account card ---------------------------------------------------
    // Unticked: the email and group are hidden and disabled (so they are not posted).
    // The server ignores them anyway and validates them only when the box is ticked.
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
                joinWarningText.textContent = "The login will work before the join date (" + parts[3] + " " + months[parseInt(parts[2], 10) - 1] + " " + parts[1] + ").";
            }
        }
        joinWarning.hidden = !show;
    }

    function syncLogin() {
        if (!loginToggle || !loginCard) return;
        var enabled = loginToggle.checked;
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
        if (joinDate) joinDate.addEventListener(type, function () { syncJoinWarning(loginToggle ? loginToggle.checked : false); });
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
