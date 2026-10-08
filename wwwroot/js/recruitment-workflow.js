(() => {
    const state = window.__hrmsRequisitionProgress ??= { bound: false, pending: null };
    const reduceMotion = window.matchMedia("(prefers-reduced-motion: reduce)");

    const tracker = () => document.querySelector("[data-requisition-progress]");
    const number = (value, fallback = -1) => {
        const parsed = Number.parseInt(value ?? "", 10);
        return Number.isFinite(parsed) ? parsed : fallback;
    };

    const captureAction = (event) => {
        const form = event.target;
        if (!(form instanceof HTMLFormElement) || !form.matches("[data-requisition-form]")) return;

        const progress = tracker();
        if (!progress) return;
        state.pending = {
            action: event.submitter?.value ?? "save",
            active: number(progress.dataset.progressActive),
            complete: number(progress.dataset.progressComplete)
        };
        progress.classList.add("is-processing");
    };

    const centerFor = (list, index) => {
        const step = list.querySelector(`[data-progress-step="${index}"]`);
        const pill = step?.querySelector(".recruitment-flow-pill");
        if (!pill) return null;
        const listRect = list.getBoundingClientRect();
        const pillRect = pill.getBoundingClientRect();
        return pillRect.left - listRect.left + pillRect.width / 2;
    };

    const celebrate = (progress, index, delay = 0) => {
        const step = progress.querySelector(`[data-progress-step="${index}"]`);
        if (!step) return;
        window.setTimeout(() => {
            step.classList.add("is-celebrating");
            window.setTimeout(() => {
                step.classList.remove("is-celebrating");
                progress.classList.remove("is-advancing");
            }, 850);
        }, delay);
    };

    const animateProgress = () => {
        const pending = state.pending;
        if (!pending) return;

        const progress = tracker();
        if (!progress) {
            state.pending = null;
            return;
        }

        progress.classList.remove("is-processing");
        const validation = document.querySelector(".company-validation-summary");
        if (validation?.textContent.trim()) {
            state.pending = null;
            return;
        }

        const destination = number(progress.dataset.progressActive, pending.active);
        state.pending = null;
        if (reduceMotion.matches || destination < 0 || pending.active < 0) {
            return;
        }

        const list = progress.querySelector(".recruitment-flow-list");
        const scroll = progress.querySelector(".recruitment-flow-scroll");
        const destinationStep = list?.querySelector(`[data-progress-step="${destination}"]`);
        if (scroll && destinationStep) {
            const scrollRect = scroll.getBoundingClientRect();
            const stepRect = destinationStep.getBoundingClientRect();
            if (stepRect.right > scrollRect.right) scroll.scrollLeft += stepRect.right - scrollRect.right + 12;
            else if (stepRect.left < scrollRect.left) scroll.scrollLeft -= scrollRect.left - stepRect.left + 12;
        }

        progress.classList.add("is-advancing");

        window.setTimeout(() => {
            const start = list ? centerFor(list, pending.active) : null;
            const end = list ? centerFor(list, destination) : null;

            if (destination > pending.active && list && start !== null && end !== null) {
                const duration = Math.min(1050, 620 + (destination - pending.active) * 140);
                const runner = document.createElement("span");
                runner.className = "recruitment-flow-runner";
                runner.setAttribute("aria-hidden", "true");
                runner.style.setProperty("--runner-start-x", `${start.toFixed(2)}px`);
                runner.style.setProperty("--runner-end-x", `${end.toFixed(2)}px`);
                runner.style.setProperty("--runner-duration", `${duration}ms`);
                list.appendChild(runner);
                requestAnimationFrame(() => runner.classList.add("is-running"));
                window.setTimeout(() => {
                    runner.remove();
                    celebrate(progress, destination);
                }, duration);
            } else {
                celebrate(progress, destination);
            }
        }, 180);

    };

    if (!state.bound) {
        document.addEventListener("submit", captureAction, true);
        document.addEventListener("hrms:page-ready", () => requestAnimationFrame(animateProgress));
        state.bound = true;
    }

    requestAnimationFrame(animateProgress);
})();
