(() => {
    const page = document.querySelector(".add-employee-modal");
    const stepper = page?.querySelector("[data-employee-stepper]");
    if (!stepper || stepper.dataset.ready) return;
    const form = page.querySelector("[data-add-employee-form]");
    const links = [...stepper.querySelectorAll("[data-employee-step]")];
    const steps = links.map(link => ({
        link,
        section: form.querySelector(link.hash),
        title: link.querySelector("[data-step-title]").textContent,
        required: link.dataset.required === "true"
    }));
    const back = form.querySelector("[data-employee-back]");
    const next = form.querySelector("[data-employee-next]");
    const submit = form.querySelector("[data-add-employee-submit]");
    const notice = form.querySelector("[data-employee-step-notice]");
    const discardDialog = page.querySelector("[data-employee-discard-dialog]");
    const visitedSteps = new Set();
    let current = 0;
    let nativeError;
    let invalidQueued = false;

    function snapshot() {
        return JSON.stringify([...new FormData(form)].flatMap(([name, value]) => {
            if (typeof value === "string") return value.trim() ? [[name, value]] : [];
            return value.name ? [[name, value.name, value.size, value.lastModified]] : [];
        }));
    }

    const initialValues = snapshot();
    form.addEventListener("employee-popup-close-request", event => {
        if (form.dataset.addEmployeeSubmitting === "true") {
            event.preventDefault();
            return;
        }
        if (form.dataset.employeeFailedSubmit !== "true" && snapshot() === initialValues) return;
        event.preventDefault();
        if (!discardDialog.open) {
            discardDialog.returnValue = "";
            discardDialog.showModal();
        }
    });
    discardDialog.addEventListener("close", () => {
        if (discardDialog.returnValue === "discard") {
            form.dispatchEvent(new Event("employee-popup-discard", { bubbles: true }));
        }
    });

    function hasOptionalValues(section) {
        return [...section.querySelectorAll("input:not([type=hidden], [readonly], [disabled]), textarea, select")]
            .some(field => field.value.trim() !== "");
    }

    function invalidField(section) {
        const controls = [...section.querySelectorAll("input, select, textarea")];
        return controls.find(control => control.willValidate && !control.closest("[hidden]") &&
            (!control.validity.valid || control.matches(".input-validation-error") ||
             (control.required && control.matches("select") && control.value === "0")));
    }

    function updateProgress() {
        let complete = 0;
        let requiredLeft = 0;
        steps.forEach(({ link, section, required }, index) => {
            const done = !invalidField(section) && (required || hasOptionalValues(section));
            complete += Number(done);
            requiredLeft += Number(required && !done);
            link.dataset.state = done ? "done" : required ? "required" : "optional";
            link.querySelector("[data-step-check]").hidden = !done;
            link.querySelector("[data-step-dot]").hidden = done || !required || !visitedSteps.has(index);
            link.querySelector("[data-step-state]").textContent = done ? t("Done") : required ? t("Required") : t("Optional");
        });
        stepper.querySelector("progress").value = complete;
        stepper.querySelector("[data-steps-complete]").textContent = t("{0} of {1} sections done", complete, steps.length);
        stepper.querySelector("[data-steps-required]").textContent = t("{0} required left", requiredLeft);
        return requiredLeft;
    }

    function showStep(index, focusHeading = false) {
        current = index;
        visitedSteps.add(index);
        const last = index === steps.length - 1;
        steps.forEach(({ section, link }, step) => {
            section.toggleAttribute("data-employee-step-hidden", step !== index);
            if (step === index) link.setAttribute("aria-current", "step");
            else link.removeAttribute("aria-current");
        });
        back.hidden = index === 0;
        next.hidden = last;
        submit.hidden = !last;
        if (!last) next.firstElementChild.textContent = t("Next: {0}", steps[index + 1].title);
        notice.hidden = true;
        updateProgress();
        const heading = steps[index].section.querySelector("h2");
        if (focusHeading) {
            heading.tabIndex = -1;
            heading.focus({ preventScroll: true });
            window.scrollTo({ top: 0 });
            steps[index].link.scrollIntoView({ block: "nearest", inline: "nearest" });
        }
    }

    function clearError() {
        if (!nativeError) return;
        const { field, hint, describedBy } = nativeError;
        field.removeAttribute("data-employee-step-error");
        if (describedBy) field.setAttribute("aria-describedby", describedBy);
        else field.removeAttribute("aria-describedby");
        hint.remove();
        nativeError = undefined;
    }

    function revealError(field) {
        const index = steps.findIndex(({ section }) => section.contains(field));
        if (index < 0) return;
        showStep(index, true);
        const accordion = field.closest("details");
        if (accordion) accordion.open = true;
        clearError();
        const missingOption = field.required && field.matches("select") && field.value === "0";
        if (missingOption || (!field.matches(".input-validation-error") && field.validationMessage)) {
            const hint = document.createElement("small");
            hint.className = "employee-step-field-error";
            hint.id = "employee-step-field-error";
            hint.textContent = field.validationMessage || t("Choose an option.");
            const describedBy = field.getAttribute("aria-describedby");
            field.setAttribute("data-employee-step-error", "");
            field.setAttribute("aria-describedby", [describedBy, hint.id].filter(Boolean).join(" "));
            field.after(hint);
            nativeError = { field, hint, describedBy };
        }
        const left = updateProgress();
        notice.textContent = left === 1 ? t("1 required section needs attention") :
            left > 1 ? t("{0} required sections need attention", left) : t("Check the highlighted field.");
        notice.hidden = false;
        field.focus({ preventScroll: true });
        field.scrollIntoView({ block: "center", behavior: "instant" });
    }

    stepper.dataset.ready = "true";
    page.querySelector("[data-add-employee-section-nav]").hidden = true;
    stepper.hidden = false;
    links.forEach((link, index) => link.addEventListener("click", event => {
        event.preventDefault();
        showStep(index, true);
    }));
    back.addEventListener("click", () => showStep(current - 1, true));
    next.addEventListener("click", () => {
        const field = invalidField(steps[current].section);
        if (field) return revealError(field);
        showStep(current + 1, true);
    });
    form.addEventListener("employee-field-error", event => revealError(event.detail));
    form.addEventListener("invalid", event => {
        event.preventDefault();
        if (invalidQueued) return;
        invalidQueued = true;
        const field = event.target;
        queueMicrotask(() => { invalidQueued = false; revealError(field); });
    }, true);
    ["input", "change", "employee-rows-change"].forEach(type => form.addEventListener(type, event => {
        const field = event.target;
        if (field.matches(".input-validation-error:not([data-validate])")) {
            field.classList.remove("input-validation-error");
            field.removeAttribute("aria-invalid");
            const message = field.closest("label")?.querySelector(".field-validation-error");
            if (message) {
                message.textContent = "";
                message.classList.replace("field-validation-error", "field-validation-valid");
            }
        }
        if (field === nativeError?.field) {
            clearError();
            notice.hidden = true;
        }
        queueMicrotask(updateProgress);
    }));
    form.addEventListener("keydown", event => {
        if (event.key !== "Enter" || event.isComposing || next.hidden ||
            !event.target.matches(".company-form-grid input:not([type=checkbox], [type=radio], [type=file])")) return;
        event.preventDefault();
        next.click();
    });
    form.addEventListener("submit", event => {
        const field = steps.map(({ section }) => invalidField(section)).find(Boolean);
        if (field) {
            event.preventDefault();
            event.stopImmediatePropagation();
            revealError(field);
        } else if (current !== steps.length - 1) {
            event.preventDefault();
            event.stopImmediatePropagation();
            next.click();
        }
    }, true);
    const serverError = form.querySelector(".input-validation-error");
    const errorStep = steps.findIndex(({ section }) => section.contains(serverError));
    const requestedStep = steps.findIndex(({ link }) => link.hash === window.location.hash);
    showStep(Math.max(0, errorStep >= 0 ? errorStep : requestedStep));
})();
