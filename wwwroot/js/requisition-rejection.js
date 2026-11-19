(() => {
    if (window.hrmsRejectionConfirmationBound) return;
    window.hrmsRejectionConfirmationBound = true;
    let pending = null;
    let confirmed = null;
    const boundDialogs = new WeakSet();

    const cancel = () => {
        const action = pending;
        pending = null;
        if (!action) return;
        if (action.dialog?.open) action.dialog.close();
        if (action.button.isConnected) action.button.focus({ preventScroll: true });
    };
    const submitConfirmed = action => {
        if (!action.form.isConnected || !action.button.isConnected || action.button.disabled
            || action.form.dataset.smoothSubmitting === "true") return;
        confirmed = action;
        action.form.dataset.rejectionConfirmed = "true";
        try { action.form.requestSubmit(action.button); }
        finally { confirmed = null; delete action.form.dataset.rejectionConfirmed; }
    };
    const ask = (form, button) => {
        if (button.disabled || form.dataset.smoothSubmitting === "true") return;
        if (pending?.form.isConnected) return;
        pending = null;
        const dialog = document.querySelector("[data-requisition-rejection-dialog]");
        if (!dialog?.showModal) {
            if (window.confirm(t("Reject this requisition? This ends the request and notifies the requester. Cancel to keep reviewing it.")))
                submitConfirmed({ form, button });
            return;
        }
        pending = { form, button, dialog };
        if (!boundDialogs.has(dialog)) {
            dialog.addEventListener("close", () => { if (pending?.dialog === dialog) cancel(); });
            boundDialogs.add(dialog);
        }
        const reason = form.querySelector('[name="Input.ApprovalComment"]')?.value.trim() || "";
        dialog.querySelector("[data-rejection-reason-text]").textContent = reason;
        dialog.querySelector("[data-rejection-reason-preview]").hidden = !reason;
        dialog.showModal();
        dialog.querySelector("[data-reject-cancel]").focus({ preventScroll: true });
    };

    document.addEventListener("click", event => {
        const reject = event.target.closest?.("[data-confirm-rejection]");
        if (reject?.form) {
            event.preventDefault();
            event.stopImmediatePropagation();
            ask(reject.form, reject);
            return;
        }
        if (event.target.closest?.("[data-reject-cancel]")) {
            event.preventDefault(); cancel(); return;
        }
        if (event.target.closest?.("[data-reject-confirm]") && pending) {
            event.preventDefault();
            const action = pending;
            pending = null;
            action.dialog.close();
            submitConfirmed(action);
        }
    }, true);
    // Cover keyboard/programmatic submissions while preserving the original
    // submitter and the dashboard's scroll-preserving submission flow.
    document.addEventListener("submit", event => {
        const form = event.target, button = event.submitter;
        if (!button?.matches("[data-confirm-rejection]")) return;
        if (confirmed?.form === form && confirmed.button === button) { confirmed = null; return; }
        event.preventDefault();
        event.stopImmediatePropagation();
        ask(form, button);
    }, true);
})();
