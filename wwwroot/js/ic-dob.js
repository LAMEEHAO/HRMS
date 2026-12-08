(function () {
    "use strict";

    function pad2(n) {
        return n < 10 ? "0" + n : String(n);
    }

    function localToday() {
        var now = new Date();
        return new Date(now.getFullYear(), now.getMonth(), now.getDate());
    }

    function tryBuildDate(year, month, day, today) {
        if (year < 1900 || month < 1 || month > 12 || day < 1) return null;
        var candidate = new Date(year, month - 1, day);
        if (candidate.getFullYear() !== year || candidate.getMonth() !== month - 1 || candidate.getDate() !== day) {
            return null;
        }
        if (candidate > today) return null;
        return year + "-" + pad2(month) + "-" + pad2(day);
    }

    function parseMalaysianNricDob(raw) {
        if (!raw) return null;
        var digits = String(raw).replace(/[-\s]+/g, "");
        if (!/^\d{12}$/.test(digits)) return null;

        var yy = parseInt(digits.slice(0, 2), 10);
        var mm = parseInt(digits.slice(2, 4), 10);
        var dd = parseInt(digits.slice(4, 6), 10);
        var today = localToday();
        var preferredYear = yy <= (today.getFullYear() % 100) ? 2000 + yy : 1900 + yy;

        var iso = tryBuildDate(preferredYear, mm, dd, today);
        if (iso) return iso;
        if (preferredYear >= 2000) {
            return tryBuildDate(preferredYear - 100, mm, dd, today);
        }
        return null;
    }

    function computeAge(dobIso) {
        var match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(dobIso || "");
        if (!match) return null;
        var year = parseInt(match[1], 10);
        var month = parseInt(match[2], 10);
        var day = parseInt(match[3], 10);
        var today = localToday();
        var dob = new Date(year, month - 1, day);
        if (dob.getFullYear() !== year || dob.getMonth() !== month - 1 || dob.getDate() !== day || dob > today) {
            return null;
        }
        var age = today.getFullYear() - year;
        var birthdayThisYear = new Date(today.getFullYear(), month - 1, day);
        if (today < birthdayThisYear) age--;
        return age >= 0 && age <= 120 ? age : null;
    }

    function findDobTarget(icInput) {
        if (icInput.dataset.dobTarget) {
            return document.querySelector(icInput.dataset.dobTarget);
        }
        var group = icInput.closest("[data-ic-dob-group]");
        return group ? group.querySelector("[data-dob-target]") : null;
    }

    function findAgeTarget(dobInput) {
        if (dobInput.dataset.ageTarget) {
            return document.querySelector(dobInput.dataset.ageTarget);
        }
        var group = dobInput.closest("[data-ic-dob-group]");
        return group ? group.querySelector("[data-age-target]") : null;
    }

    function syncAgeFromDob(dobInput) {
        var ageInput = findAgeTarget(dobInput);
        if (!ageInput) return;
        var age = computeAge(dobInput.value);
        if (age === null) return;
        var min = ageInput.min !== "" ? parseInt(ageInput.min, 10) : null;
        var max = ageInput.max !== "" ? parseInt(ageInput.max, 10) : null;
        if ((min !== null && age < min) || (max !== null && age > max)) return;
        if (ageInput.value !== String(age)) {
            ageInput.value = String(age);
        }
    }

    function syncDobFromIc(icInput) {
        var dob = parseMalaysianNricDob(icInput.value);
        if (!dob) return;
        var dobInput = findDobTarget(icInput);
        if (!dobInput) return;
        if (dobInput.value !== dob) {
            dobInput.value = dob;
            dobInput.dispatchEvent(new Event("change", { bubbles: true }));
        } else {
            syncAgeFromDob(dobInput);
        }
    }

    document.addEventListener("input", function (event) {
        var icInput = event.target.closest("[data-ic-source]");
        if (icInput) {
            syncDobFromIc(icInput);
            return;
        }
        var dobInput = event.target.closest("[data-dob-target]");
        if (dobInput) {
            syncAgeFromDob(dobInput);
        }
    });

    document.addEventListener("change", function (event) {
        var icInput = event.target.closest("[data-ic-source]");
        if (icInput) {
            syncDobFromIc(icInput);
            return;
        }
        var dobInput = event.target.closest("[data-dob-target]");
        if (dobInput) {
            syncAgeFromDob(dobInput);
        }
    });

    function initExisting() {
        document.querySelectorAll("[data-ic-source]").forEach(function (icInput) {
            var dobInput = findDobTarget(icInput);
            if (dobInput && !dobInput.value) {
                syncDobFromIc(icInput);
            }
        });
        document.querySelectorAll("[data-dob-target]").forEach(function (dobInput) {
            var ageInput = findAgeTarget(dobInput);
            if (dobInput.value && ageInput && !ageInput.value) {
                syncAgeFromDob(dobInput);
            }
        });
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initExisting);
    } else {
        initExisting();
    }
})();
