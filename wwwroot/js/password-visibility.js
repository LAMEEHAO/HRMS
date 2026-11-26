(() => {
    document.querySelectorAll("[data-parameter-password-toggle]").forEach((button) => {
        button.addEventListener("click", () => {
            const field = button.closest("[data-parameter-password-field]");
            const input = field?.querySelector("input");
            if (!input) return;

            const show = input.type === "password";
            input.type = show ? "text" : "password";
            button.setAttribute("aria-pressed", show.toString());
            button.setAttribute("aria-label", show ? t('Hide password') : t('Show password'));
            button.querySelector(".icon-eye")?.toggleAttribute("hidden", !show);
            button.querySelector(".icon-eye-off")?.toggleAttribute("hidden", show);
            input.focus({ preventScroll: true });
        });
    });

    document.querySelectorAll("[data-email-smtp-toggle]").forEach((checkbox) => {
        const form = checkbox.closest("form");
        const fields = form?.querySelector("[data-email-smtp-fields]");
        if (!fields) return;
        const sync = () => {
            fields.hidden = !checkbox.checked;
        };
        checkbox.addEventListener("change", sync);
        sync();
    });
})();
