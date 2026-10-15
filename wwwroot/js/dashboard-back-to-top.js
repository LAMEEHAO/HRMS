(() => {
    const button = document.querySelector("[data-back-to-top]");
    const scroller = document.querySelector(".dashboard-main");
    if (!button || !scroller || button.dataset.initialized) return;
    button.dataset.initialized = "true";

    let queued = false;
    let scrolling = false;
    let hovered = false;
    let focused = false;
    let idleTimer;
    const idleDelay = 2000;
    const update = () => {
        queued = false;
        // Keep short pages uncluttered; show only after a meaningful scroll.
        const deepEnough = scroller.scrollTop >= Math.max(600, scroller.clientHeight * 0.8);
        const visible = deepEnough && (scrolling || hovered || focused);
        button.classList.toggle("is-visible", visible);
        button.disabled = !visible;
        button.tabIndex = visible ? 0 : -1;
        button.setAttribute("aria-hidden", String(!visible));
    };
    const scheduleUpdate = () => {
        if (queued) return;
        queued = true;
        window.requestAnimationFrame(update);
    };
    const onScroll = () => {
        scrolling = true;
        window.clearTimeout(idleTimer);
        idleTimer = window.setTimeout(() => {
            scrolling = false;
            scheduleUpdate();
        }, idleDelay);
        scheduleUpdate();
    };
    const reset = () => {
        window.clearTimeout(idleTimer);
        scrolling = false;
        hovered = false;
        focused = false;
        scheduleUpdate();
    };

    // Do not fade away while someone is pointing at or using the button.
    button.addEventListener("pointerenter", () => { hovered = true; scheduleUpdate(); });
    button.addEventListener("pointerleave", () => { hovered = false; scheduleUpdate(); });
    button.addEventListener("focus", () => { focused = true; scheduleUpdate(); });
    button.addEventListener("blur", () => { focused = false; scheduleUpdate(); });
    button.addEventListener("click", () => {
        const reduceMotion = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
        scroller.scrollTo({ top: 0, behavior: reduceMotion ? "instant" : "smooth" });
    });
    scroller.addEventListener("scroll", onScroll, { passive: true });
    window.addEventListener("resize", scheduleUpdate);
    window.addEventListener("pageshow", reset);
    document.addEventListener("hrms:page-ready", reset);
    update();
})();
