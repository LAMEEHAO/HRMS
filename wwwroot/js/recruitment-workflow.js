(() => {
    const state = window.__hrmsRequisitionProgress ??= { bound: false, pending: null, cancelAnimation: null };
    const reduceMotion = window.matchMedia("(prefers-reduced-motion: reduce)");

    const tracker = () => document.querySelector("[data-requisition-progress]");
    const number = (value, fallback = -1) => {
        const parsed = Number.parseInt(value ?? "", 10);
        return Number.isFinite(parsed) ? parsed : fallback;
    };

    const connectionsBetween = (list, from, to) => {
        const lines = [];
        for (let index = from; list && index < to; index++) {
            const line = list.querySelector(`[data-progress-step="${index}"]`)?.querySelector(".recruitment-flow-line");
            if (line) lines.push(line);
        }
        return lines;
    };
    const clearConnections = lines => lines.forEach(line => {
        line.classList.remove("is-connecting", "is-filling");
        ["--connection-span", "--connection-start-x", "--connection-end-x", "--connection-duration"]
            .forEach(name => line.style.removeProperty(name));
    });
    state.prepareConnections = () => {
        const progress = tracker(), pending = state.pending;
        if (!progress || !pending || reduceMotion.matches
            || document.querySelector(".company-validation-summary")?.textContent.trim()) return;
        const destination = number(progress.dataset.progressActive, pending.active);
        if (pending.active < 0 || destination <= pending.active) return;
        state.cancelAnimation?.();
        const lines = connectionsBetween(progress.querySelector(".recruitment-flow-list"), pending.active, destination);
        progress.classList.add("is-advancing");
        lines.forEach(line => line.classList.add("is-connecting"));
        state.cancelAnimation = () => {
            clearConnections(lines);
            progress.classList.remove("is-advancing");
            state.cancelAnimation = null;
        };
    };

    const captureAction = (event) => {
        const form = event.target;
        if (!(form instanceof HTMLFormElement) || !form.matches("[data-requisition-form]")) return;
        if (event.defaultPrevented || event.submitter?.matches?.("[data-confirm-rejection]") && form.dataset.rejectionConfirmed !== "true") return;

        const progress = tracker();
        if (!progress) return;
        state.cancelAnimation?.();
        state.generation = (state.generation ?? 0) + 1;
        state.pending = {
            action: event.submitter?.value ?? "save",
            active: number(progress.dataset.progressActive),
            complete: number(progress.dataset.progressComplete)
        };
        progress.classList.add("is-processing");
    };

    const markerFor = (list, index) => {
        const step = list.querySelector(`[data-progress-step="${index}"]`);
        const marker = step?.querySelector(".recruitment-flow-marker");
        if (!marker) return null;
        const listRect = list.getBoundingClientRect();
        const markerRect = marker.getBoundingClientRect();
        return {
            x: markerRect.left - listRect.left + markerRect.width / 2,
            y: markerRect.top - listRect.top + markerRect.height / 2,
            size: markerRect.width
        };
    };

    const celebrate = (progress, index) => {
        const step = progress.querySelector(`[data-progress-step="${index}"]`);
        if (!step) return;
        step.classList.add("is-celebrating");
        const timeout = window.setTimeout(() => {
            step.classList.remove("is-celebrating");
            progress.classList.remove("is-advancing");
            state.cancelAnimation = null;
        }, 850);
        state.cancelAnimation = () => {
            window.clearTimeout(timeout);
            step.classList.remove("is-celebrating");
            progress.classList.remove("is-advancing");
            state.cancelAnimation = null;
        };
    };

    const animateProgress = async () => {
        const pending = state.pending;
        if (!pending) return;
        const generation = state.generation;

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
        state.cancelAnimation?.();
        if (reduceMotion.matches || destination < 0 || pending.active < 0) {
            return;
        }

        const list = progress.querySelector(".recruitment-flow-list");
        const scroll = progress.querySelector(".recruitment-flow-scroll");
        const connections = connectionsBetween(list, pending.active, destination);
        connections.forEach(line => line.classList.add("is-connecting"));
        const resetConnections = () => clearConnections(connections);
        // Also clean up if another action interrupts font/layout preparation.
        const cancelPreparation = () => {
            resetConnections();
            progress.classList.remove("is-advancing");
            state.cancelAnimation = null;
        };
        state.cancelAnimation = cancelPreparation;
        const destinationStep = list?.querySelector(`[data-progress-step="${destination}"]`);
        if (scroll && destinationStep) {
            const scrollRect = scroll.getBoundingClientRect();
            const stepRect = destinationStep.getBoundingClientRect();
            if (stepRect.right > scrollRect.right) scroll.scrollLeft += stepRect.right - scrollRect.right + 12;
            else if (stepRect.left < scrollRect.left) scroll.scrollLeft -= scrollRect.left - stepRect.left + 12;
        }

        progress.classList.add("is-advancing");

        // Measure actual circle centres after layout/fonts settle, not label midpoints.
        // There is no staggered entrance animation to change geometry underneath us.
        if (document.fonts) await document.fonts.ready;
        await new Promise(resolve => requestAnimationFrame(resolve));
        if (state.generation !== generation) return;
        if (!progress.isConnected || tracker() !== progress || state.pending) {
            cancelPreparation();
            return;
        }
        const start = list ? markerFor(list, pending.active) : null;
        const end = list ? markerFor(list, destination) : null;

        if (destination > pending.active && list && start !== null && end !== null) {
            const duration = Math.min(1050, 620 + (destination - pending.active) * 140);
            const listRect = list.getBoundingClientRect();
            const span = Math.max(1, end.x - start.x);
            connections.forEach(line => {
                const left = line.getBoundingClientRect().left - listRect.left;
                // The green rectangle's leading edge shares the circle's exact
                // coordinates and timing. Each connector clips it to its own gap.
                line.style.setProperty("--connection-span", `${span.toFixed(2)}px`);
                line.style.setProperty("--connection-start-x", `${(start.x - left - span).toFixed(2)}px`);
                line.style.setProperty("--connection-end-x", `${(end.x - left - span).toFixed(2)}px`);
                line.style.setProperty("--connection-duration", `${duration}ms`);
            });
            const runner = document.createElement("span");
            runner.className = "recruitment-flow-runner";
            runner.setAttribute("aria-hidden", "true");
            runner.style.setProperty("--runner-start-x", `${start.x.toFixed(2)}px`);
            runner.style.setProperty("--runner-start-y", `${start.y.toFixed(2)}px`);
            runner.style.setProperty("--runner-end-x", `${end.x.toFixed(2)}px`);
            runner.style.setProperty("--runner-end-y", `${end.y.toFixed(2)}px`);
            runner.style.setProperty("--runner-size", `${end.size.toFixed(2)}px`);
            runner.style.setProperty("--runner-duration", `${duration}ms`);
            list.appendChild(runner);
            let finished = false;
            let timeout;
            let observer;
            const cleanup = () => {
                if (finished) return false;
                finished = true;
                window.clearTimeout(timeout);
                observer?.disconnect();
                resetConnections();
                runner.removeEventListener("animationend", arrived);
                runner.remove();
                state.cancelAnimation = null;
                return true;
            };
            const arrived = () => {
                if (cleanup() && progress.isConnected) celebrate(progress, destination);
            };
            state.cancelAnimation = () => {
                cleanup();
                progress.classList.remove("is-advancing");
            };
            // A resized sidebar/window changes the endpoint: finish safely rather
            // than letting an old coordinate slide across the checkpoint text.
            const width = list.getBoundingClientRect().width;
            observer = new ResizeObserver(() => {
                if (Math.abs(list.getBoundingClientRect().width - width) > 1) arrived();
            });
            observer.observe(list);
            runner.addEventListener("animationend", arrived);
            requestAnimationFrame(() => {
                if (!finished) {
                    runner.classList.add("is-running");
                    connections.forEach(line => line.classList.add("is-filling"));
                }
            });
            timeout = window.setTimeout(arrived, duration + 150); // fallback for interrupted CSS animations
        } else {
            resetConnections();
            celebrate(progress, destination);
        }

    };

    if (state.bindingVersion !== 2) {
        document.addEventListener("submit", captureAction, true);
        // Capture phase schedules this version before any legacy page-ready handler
        // left in an already-open dashboard after a hot-reloaded asset update.
        document.addEventListener("hrms:page-ready", () => requestAnimationFrame(animateProgress), true);
        state.bound = true;
        state.bindingVersion = 2;
    }

    requestAnimationFrame(animateProgress);
})();
