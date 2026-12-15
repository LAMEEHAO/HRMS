(() => {
    if (window.workspaceDashboardBound) return;
    window.workspaceDashboardBound = true;
    const animateMetrics = () => {
        if (matchMedia("(prefers-reduced-motion: reduce)").matches) return;
        const observer = new IntersectionObserver(entries => {
            for (const { target, isIntersecting } of entries) {
                if (!isIntersecting) continue;
                observer.unobserve(target);
                const value = target.textContent.trim();
                const number = Number(value.replace(/[^0-9]/g, ""));
                if (!number) continue;
                const started = performance.now();
                const formatter = new Intl.NumberFormat(document.documentElement.lang || undefined);
                function frame(now) {
                    const progress = Math.min(1, (now - started) / 180);
                    target.textContent = progress === 1 ? value : formatter.format(Math.round(progress * number));
                    if (progress < 1 && target.isConnected) requestAnimationFrame(frame);
                }
                requestAnimationFrame(frame);
            }
        });
        document.querySelectorAll("[data-workspace-dashboard] [data-count-up]").forEach(metric => observer.observe(metric));
    };
    document.addEventListener("click", event => {
        const button = event.target.closest("[data-workspace-dashboard] [data-pay-amount]");
        if (!button) return;
        const reveal = button.getAttribute("aria-pressed") !== "true";
        const original = button.dataset.revealLabel ?? button.textContent;
        button.dataset.revealLabel = original;
        button.closest(".workspace-stat").querySelector("[data-pay-mask]").textContent = reveal ? button.dataset.payAmount : "••••••";
        button.textContent = reveal ? button.dataset.hideLabel : original;
        button.setAttribute("aria-pressed", String(reveal));
    });
    animateMetrics();
    document.addEventListener("hrms:page-ready", animateMetrics);
})();
