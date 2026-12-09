(function () {
    "use strict";

    function toUpperPreservingCaret(el) {
        if (!el || typeof el.value !== "string") return;
        var upper = el.value.toUpperCase();
        if (el.value === upper) return;
        var start = null;
        var end = null;
        try {
            start = el.selectionStart;
            end = el.selectionEnd;
        } catch (e) {
            // Some input types do not expose selection indices.
        }
        el.value = upper;
        if (start !== null && end !== null) {
            try {
                el.setSelectionRange(start, end);
            } catch (e) {
                // Ignore if element lost focus or does not allow selection range.
            }
        }
    }

    document.addEventListener("input", function (event) {
        var el = event.target.closest("[data-uppercase]");
        if (el) toUpperPreservingCaret(el);
    });

    document.addEventListener("blur", function (event) {
        var el = event.target.closest("[data-uppercase]");
        if (!el || typeof el.value !== "string") return;
        var cleaned = el.value.trim().toUpperCase();
        if (el.value !== cleaned) el.value = cleaned;
    }, true);

    function initExisting() {
        document.querySelectorAll("[data-uppercase]").forEach(function (el) {
            toUpperPreservingCaret(el);
        });
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initExisting);
    } else {
        initExisting();
    }
})();
