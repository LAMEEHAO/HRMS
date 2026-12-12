(function () {
    "use strict";

    function t(key) {
        return typeof window.t === "function" ? window.t(key) : key;
    }

    var PERSON_NAME_RE = /^[A-Z][A-Z\s'.\/@-]{1,199}$/;
    var NRIC_RE = /^\d{6}-?\d{2}-?\d{4}$/;
    var PASSPORT_RE = /^[A-Z0-9]{6,20}$/;
    var EPF_RE = /^\d{7,9}$/;
    var FOREIGN_SOCSO_RE = /^[A-Z0-9]{8,15}$/;
    var TIN_RE = /^(IG|SG|OG)\d{10,12}$/;
    var BANK_ACCOUNT_RE = /^[0-9 -]+$/;
    var PHONE_RE = /^\+?[0-9][0-9 \-()]{6,24}$/;
    var MY_POSTCODE_RE = /^\d{5}$/;
    var INTL_POSTCODE_RE = /^[A-Z0-9 -]{3,12}$/;
    var EMAIL_RE = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

    function collapseUpper(value) {
        if (!value) return "";
        return String(value).trim().replace(/\s+/g, " ").toUpperCase();
    }

    function compactUpper(value) {
        if (!value) return "";
        return String(value).replace(/[\s-]+/g, "").toUpperCase();
    }

    function localToday() {
        var now = new Date();
        return new Date(now.getFullYear(), now.getMonth(), now.getDate());
    }

    function isValidCalendarDate(year, month, day, today) {
        if (year < 1900 || month < 1 || month > 12 || day < 1) return false;
        var d = new Date(year, month - 1, day);
        if (d.getFullYear() !== year || d.getMonth() !== month - 1 || d.getDate() !== day) return false;
        return d <= today;
    }

    function isValidMalaysianNric(raw) {
        var trimmed = String(raw || "").trim();
        if (!NRIC_RE.test(trimmed)) return false;
        var digits = trimmed.replace(/-/g, "");
        if (!/^\d{12}$/.test(digits)) return false;
        var yy = parseInt(digits.slice(0, 2), 10);
        var mm = parseInt(digits.slice(2, 4), 10);
        var dd = parseInt(digits.slice(4, 6), 10);
        var today = localToday();
        var preferredYear = yy <= (today.getFullYear() % 100) ? 2000 + yy : 1900 + yy;
        if (isValidCalendarDate(preferredYear, mm, dd, today)) return true;
        return preferredYear >= 2000 && isValidCalendarDate(preferredYear - 100, mm, dd, today);
    }

    function formatNricIfCompact(raw) {
        var compact = compactUpper(raw);
        if (compact.length === 12 && /^\d{12}$/.test(compact) && isValidMalaysianNric(compact)) {
            return compact.slice(0, 6) + "-" + compact.slice(6, 8) + "-" + compact.slice(8);
        }
        return null;
    }

    function resolvePostcodeCountry(el) {
        var selector = el.dataset.postcodeCountry;
        if (!selector) return "";
        var scope = el.form || document;
        var countryEl = scope.querySelector(selector) || document.querySelector(selector);
        return countryEl ? collapseUpper(countryEl.value) : "";
    }

    function validateByRule(rule, raw, el) {
        var trimmed = String(raw || "").trim();
        if (!trimmed) {
            return el.required && el.dataset.validationTouched === "true"
                ? t("This field is required.")
                : "";
        }

        switch (rule) {
            case "person-name":
                return PERSON_NAME_RE.test(collapseUpper(trimmed))
                    ? ""
                    : t("Enter a valid name using letters and Malaysian name punctuation only.");

            case "nric":
                return isValidMalaysianNric(trimmed)
                    ? ""
                    : t("Enter a valid 12-digit Malaysian NRIC / IC number (e.g. 900101-14-1234).");

            case "passport": {
                var passport = trimmed.replace(/\s+/g, "").toUpperCase();
                return PASSPORT_RE.test(passport)
                    ? ""
                    : t("Enter a valid passport number (6 to 20 letters or digits).");
            }

            case "dependant-id": {
                var depPassport = trimmed.replace(/\s+/g, "").toUpperCase();
                return isValidMalaysianNric(trimmed) || PASSPORT_RE.test(depPassport)
                    ? ""
                    : t("Enter a valid 12-digit Malaysian NRIC / IC number or passport number (6 to 20 letters or digits).");
            }

            case "epf":
                return EPF_RE.test(compactUpper(trimmed))
                    ? ""
                    : t("Enter a valid EPF number (7 to 9 digits).");

            case "socso":
                return isValidMalaysianNric(trimmed) || FOREIGN_SOCSO_RE.test(compactUpper(trimmed))
                    ? ""
                    : t("Enter a valid SOCSO number (12-digit NRIC or 8–15 alphanumeric foreign worker number).");

            case "tin":
                return TIN_RE.test(compactUpper(trimmed))
                    ? ""
                    : t("Enter a valid LHDN income tax number (e.g. IG12345678900).");

            case "bank-account": {
                if (trimmed.length > 60 || !BANK_ACCOUNT_RE.test(trimmed)) {
                    return t("Enter a valid bank account number (8 to 20 digits).");
                }
                var bankDigits = trimmed.replace(/\D+/g, "");
                return bankDigits.length >= 8 && bankDigits.length <= 20
                    ? ""
                    : t("Enter a valid bank account number (8 to 20 digits).");
            }

            case "phone": {
                if (!PHONE_RE.test(trimmed)) {
                    return t("Enter a valid phone number (8 to 15 digits).");
                }
                var phoneDigits = trimmed.replace(/\D+/g, "");
                return phoneDigits.length >= 8 && phoneDigits.length <= 15
                    ? ""
                    : t("Enter a valid phone number (8 to 15 digits).");
            }

            case "email":
                return trimmed.length <= 320 && EMAIL_RE.test(trimmed)
                    ? ""
                    : t("Enter a valid email address.");

            case "postcode": {
                var country = resolvePostcodeCountry(el);
                var upperPostcode = collapseUpper(trimmed);
                if (!country || country === "MALAYSIA" || country === "MY") {
                    return MY_POSTCODE_RE.test(upperPostcode)
                        ? ""
                        : t("Enter a valid 5-digit Malaysian postcode.");
                }
                return INTL_POSTCODE_RE.test(upperPostcode)
                    ? ""
                    : t("Enter a valid postcode.");
            }

            case "postcode-any":
                return INTL_POSTCODE_RE.test(collapseUpper(trimmed))
                    ? ""
                    : t("Enter a valid postcode.");

            default:
                return "";
        }
    }

    function findErrorContainer(el) {
        var label = el.closest("label");
        if (label) return label;
        return el.parentElement;
    }

    function findServerErrorSpan(el, container) {
        if (!container || !el.name) return null;
        var spans = container.querySelectorAll("[data-valmsg-for]");
        for (var i = 0; i < spans.length; i++) {
            if (spans[i].getAttribute("data-valmsg-for") === el.name) {
                return spans[i];
            }
        }
        return null;
    }

    function findOrCreateLiveErrorSpan(el, container) {
        var serverSpan = findServerErrorSpan(el, container);
        if (serverSpan) return serverSpan;

        if (!container) return null;
        var existing = container.querySelector("[data-live-error='true']");
        if (existing) return existing;

        var span = document.createElement("span");
        span.className = "field-validation-message field-validation-valid live-validation-message";
        span.setAttribute("data-live-error", "true");
        span.setAttribute("role", "alert");
        el.insertAdjacentElement("afterend", span);
        return span;
    }

    function applyValidationState(el, errorMessage) {
        var container = findErrorContainer(el);
        if (errorMessage) {
            el.classList.add("input-validation-error");
            el.setAttribute("aria-invalid", "true");
            var span = findOrCreateLiveErrorSpan(el, container);
            if (span) {
                span.textContent = errorMessage;
                span.classList.remove("field-validation-valid");
                span.classList.add("field-validation-error");
                span.style.display = "block";
            }
            return false;
        }

        el.classList.remove("input-validation-error");
        el.removeAttribute("aria-invalid");
        if (container) {
            var serverSpan = findServerErrorSpan(el, container);
            if (serverSpan) {
                serverSpan.textContent = "";
                serverSpan.classList.remove("field-validation-error");
                serverSpan.classList.add("field-validation-valid");
                serverSpan.style.display = "";
            }
            var liveSpan = container.querySelector("[data-live-error='true']");
            if (liveSpan) {
                liveSpan.textContent = "";
                liveSpan.classList.remove("field-validation-error");
                liveSpan.classList.add("field-validation-valid");
                liveSpan.style.display = "none";
            }
        }
        return true;
    }

    function validateControl(el) {
        if (!el || el.disabled || !el.dataset || !el.dataset.validate) return true;
        var message = validateByRule(el.dataset.validate, el.value, el);
        return applyValidationState(el, message);
    }

    function normalizeOnBlur(el) {
        if (!el || typeof el.value !== "string") return;
        var rule = el.dataset.validate;
        if (!rule) return;

        if (rule === "email") {
            var lowered = el.value.trim().toLowerCase();
            if (el.value !== lowered) el.value = lowered;
            return;
        }

        if (rule === "nric" || rule === "dependant-id" || rule === "socso") {
            var formatted = formatNricIfCompact(el.value);
            if (formatted && el.value !== formatted) {
                el.value = formatted;
            }
        }
    }

    function isControlActiveForSubmit(el) {
        if (!el || el.disabled || el.readOnly) return false;
        if (el.closest("[hidden]")) return false;
        var details = el.closest("details");
        if (details && !details.open && !details.matches(".add-employee-background-list")) return false;
        return true;
    }

    function shouldSkipSubmitValidation(event) {
        var submitter = event.submitter;
        if (!submitter) return false;
        if (submitter.hasAttribute("formnovalidate")) return true;
        if (submitter.name === "operation") {
            var op = (submitter.value || "").toLowerCase();
            if (op === "draft" || op === "education" || op === "employment" || op === "referee" || op === "upload") {
                return true;
            }
        }
        return false;
    }

    document.addEventListener("input", function (event) {
        var target = event.target;
        var el = target && target.closest ? target.closest("[data-validate]") : null;
        if (el) {
            validateControl(el);
            return;
        }

        // Re-validate postcode inputs live when their linked country field changes.
        if (target && target.id && target.form) {
            var linked = target.form.querySelectorAll("[data-validate='postcode'][data-postcode-country]");
            for (var i = 0; i < linked.length; i++) {
                if (linked[i].value && linked[i].value.trim()) {
                    validateControl(linked[i]);
                }
            }
        }
    });

    document.addEventListener("blur", function (event) {
        var el = event.target && event.target.closest ? event.target.closest("[data-validate]") : null;
        if (!el) return;
        normalizeOnBlur(el);
        el.dataset.validationTouched = "true";
        validateControl(el);
    }, true);

    document.addEventListener("submit", function (event) {
        var form = event.target;
        if (!form || !form.querySelectorAll) return;
        if (form.getAttribute("data-preview-form") === "true") return;
        if (shouldSkipSubmitValidation(event)) return;

        var controls = form.querySelectorAll("[data-validate]");
        var firstInvalid = null;
        for (var i = 0; i < controls.length; i++) {
            var el = controls[i];
            if (!isControlActiveForSubmit(el)) continue;
            normalizeOnBlur(el);
            el.dataset.validationTouched = "true";
            if (!validateControl(el) && !firstInvalid) {
                firstInvalid = el;
            }
        }

        if (firstInvalid) {
            event.preventDefault();
            event.stopImmediatePropagation();
            var accordion = firstInvalid.closest("details.add-employee-background-list");
            if (accordion) accordion.open = true;
            if (form.closest(".add-employee-modal")) {
                form.dispatchEvent(new CustomEvent("employee-field-error", { detail: firstInvalid }));
            }
            var reduced = window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches;
            firstInvalid.focus({ preventScroll: true });
            firstInvalid.scrollIntoView({ block: "center", behavior: reduced ? "auto" : "smooth" });
        }
    }, true);
})();
