(() => {
    if (window.hrmsSlidingTabs) return;

    const selector = "[data-sliding-tabs]";
    const motion = matchMedia("(prefers-reduced-motion: reduce)");
    const mounted = new Map();
    const tabs = list => [...list.querySelectorAll('[role="tab"]')];
    const selected = list => list?.querySelector('[role="tab"][aria-selected="true"]');
    const duration = 250;
    const easing = "cubic-bezier(.4, 0, .2, 1)";
    const bounds = tab => ({ x: tab.offsetLeft, y: tab.offsetTop, width: tab.offsetWidth, height: tab.offsetHeight });

    function measure(list) {
        const tab = list.querySelector("[data-tab-pending]") ?? selected(list);
        if (!tab || !tab.offsetWidth) return;
        const { x, y, width, height } = bounds(tab);
        list.style.setProperty("--tab-offset", `${x}px`);
        list.style.setProperty("--tab-width", `${width}px`);
        list.style.setProperty("--tab-height", `${height}px`);
        list.style.setProperty("--tab-top", `${y}px`);
        list.style.setProperty("--tab-bottom", `${y + height - 3}px`);
        if (!list.hasAttribute("data-tab-ready")) requestAnimationFrame(() => {
            list.dataset.tabReady = "";
        });
    }

    function reveal(list, tab) {
        const track = list.getBoundingClientRect();
        const label = tab.getBoundingClientRect();
        if (label.left < track.left) list.scrollLeft += label.left - track.left - 4;
        else if (label.right > track.right) list.scrollLeft += label.right - track.right + 4;
    }

    function mount(list) {
        if (mounted.has(list)) return;
        measure(list);
        const active = selected(list);
        if (active) reveal(list, active);
        const observer = new ResizeObserver(() => measure(list));
        observer.observe(list);
        tabs(list).forEach(tab => observer.observe(tab));
        mounted.set(list, observer);
    }

    function scan() {
        for (const [list, observer] of mounted) {
            if (list.isConnected) continue;
            observer.disconnect();
            mounted.delete(list);
        }
        document.querySelectorAll(selector).forEach(mount);
    }

    function activate(list, tab) {
        if (!tab || !list.contains(tab)) return;
        const previous = selected(list);
        if (previous === tab) return;
        const findPanel = item => document.getElementById(item?.getAttribute("aria-controls"));
        const outgoing = findPanel(previous);
        const incoming = findPanel(tab);
        const direction = previous && tab.offsetLeft < previous.offsetLeft ? -1 : 1;
        tabs(list).forEach(item => {
            item.setAttribute("aria-selected", String(item === tab));
            item.tabIndex = item === tab ? 0 : -1;
        });
        if (outgoing) {
            outgoing.getAnimations().forEach(animation => animation.cancel());
            outgoing.hidden = true;
        }
        if (incoming) {
            incoming.hidden = false;
            incoming.getAnimations().forEach(animation => animation.cancel());
            if (!motion.matches) incoming.animate(
                [{ opacity: 0, transform: `translateX(${-direction * 8}px)` }, { opacity: 1, transform: "translateX(0)" }],
                { duration: 200, easing });
        }
        measure(list);
        reveal(list, tab);
    }

    document.addEventListener("click", event => {
        const tab = event.target.closest('[role="tab"]');
        const list = tab?.closest("[data-local-tabs]");
        if (!list || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
        event.preventDefault();
        activate(list, tab);
    });

    function begin(tab, signal) {
        const list = tab?.closest(selector);
        if (!list?.isConnected) return;
        const started = performance.now();
        tab.dataset.tabPending = "";
        measure(list);
        reveal(list, tab);
        const reset = () => {
            delete tab.dataset.tabPending;
            if (list.isConnected) measure(list);
            signal.removeEventListener("abort", reset);
        };
        signal.addEventListener("abort", reset, { once: true });
        return { tab, started, reset };
    }

    document.addEventListener("keydown", event => {
        const tab = event.target.closest('[role="tab"]');
        const list = tab?.closest(selector);
        if (!list || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return;
        const choices = tabs(list);
        const index = choices.indexOf(tab);
        const forward = getComputedStyle(list).direction === "rtl" ? -1 : 1;
        let next;
        switch (event.key) {
            case "ArrowRight": next = index + forward; break;
            case "ArrowLeft": next = index - forward; break;
            case "Home": next = 0; break;
            case "End": next = choices.length - 1; break;
            case " ": next = index; break;
            default: return;
        }
        event.preventDefault();
        const target = choices[(next + choices.length) % choices.length];
        target.focus({ preventScroll: true });
        reveal(list, target);
        target.click();
    });

    async function prepare(current, next, signal, pending) {
        const clickedList = pending?.tab.closest(selector);
        for (const list of clickedList ? [clickedList] : current.querySelectorAll(selector)) {
            const panelId = list.dataset.slidingTabs;
            const nextList = next.querySelector(`[data-sliding-tabs="${CSS.escape(panelId)}"]`);
            const oldTab = selected(list);
            const newTab = selected(nextList);
            const panel = document.getElementById(panelId);
            if (!panel || !oldTab || !newTab) continue;
            const restoreFocus = list.contains(document.activeElement) || (clickedList && document.activeElement === document.body);
            const changed = oldTab.id !== newTab.id;
            if (!changed && !clickedList) continue;

            const to = tabs(list).find(tab => tab.id === newTab.id);
            const distance = to ? to.offsetLeft - oldTab.offsetLeft : 0;
            const state = {
                panelId, changed, direction: distance < 0 ? -1 : 1,
                height: panel.getBoundingClientRect().height, scrollLeft: list.scrollLeft,
                restoreFocus
            };
            if (changed && !motion.matches) {
                const exit = panel.animate([{ opacity: getComputedStyle(panel).opacity }, { opacity: 0 }], { duration: 100, fill: "forwards" });
                const cancel = () => exit.cancel();
                signal.addEventListener("abort", cancel, { once: true });
                await exit.finished.catch(() => {});
                signal.removeEventListener("abort", cancel);
                exit.cancel();
            }
            if (signal.aborted) return;
            const indicator = list.querySelector(".sliding-tab-indicator")?.getBoundingClientRect();
            const x = indicator && indicator.left - list.getBoundingClientRect().left - list.clientLeft + list.scrollLeft;
            state.from = indicator?.width ? { x, width: indicator.width } : bounds(oldTab);
            state.slideTime = pending?.tab.id === newTab.id
                ? Math.max(0, duration - (performance.now() - pending.started))
                : duration;
            state.labels = [...new Set([oldTab, to, pending?.tab].filter(Boolean))].map(tab => ({
                id: tab.id, text: colors(tab), badge: colors(tab.querySelector("[data-tab-count]"))
            }));
            return state;
        }
    }

    function colors(element) {
        if (!element) return null;
        const { color, backgroundColor } = getComputedStyle(element);
        return { color, backgroundColor };
    }

    function finish(root, state) {
        scan();
        const { panelId, changed, from, direction, height, scrollLeft, restoreFocus, slideTime, labels } = state;
        const list = root.querySelector(`[data-sliding-tabs="${CSS.escape(panelId)}"]`);
        const tab = selected(list);
        const panel = document.getElementById(panelId);
        if (!tab || !panel) return;
        list.scrollLeft = scrollLeft;
        reveal(list, tab);
        if (restoreFocus) tab.focus({ preventScroll: true });
        if (motion.matches) return;

        const to = bounds(tab);
        const indicator = list.querySelector(".sliding-tab-indicator");
        const slide = slideTime > 0 && (Math.abs(from.x - to.x) > 0.5 || Math.abs(from.width - to.width) > 0.5)
            ? indicator?.animate(
                [from, to].map(rect => ({ transform: `translateX(${rect.x}px)`, width: `${rect.width}px` })),
                { duration: slideTime, easing })
            : null;
        const fades = [];
        for (const previous of labels) {
            const label = document.getElementById(previous.id);
            if (!label) continue;
            fades.push(label.animate([{ color: previous.text.color }, { color: colors(label).color }], { duration: 150 }));
            const badge = label.querySelector("[data-tab-count]");
            if (badge && previous.badge) fades.push(badge.animate([previous.badge, colors(badge)], { duration: 150 }));
        }

        let enter;
        if (changed) {
            panel.style.minHeight = `${height}px`;
            enter = panel.animate(
                [{ opacity: 0, transform: `translateX(${-direction * 8}px)` }, { opacity: 1, transform: "translateX(0)" }],
                { duration: 200, easing });
            const releaseHeight = () => panel.style.removeProperty("min-height");
            enter.finished.then(releaseHeight, releaseHeight);
        }
        const animations = [enter, slide, ...fades].filter(Boolean);
        const cancelMotion = () => animations.forEach(animation => animation.cancel());
        motion.addEventListener("change", cancelMotion);
        Promise.allSettled(animations.map(animation => animation.finished))
            .then(() => motion.removeEventListener("change", cancelMotion));
    }

    window.hrmsSlidingTabs = { begin, prepare, finish, activate, scan, measure };
    document.addEventListener("hrms:page-ready", scan);
    document.fonts?.ready.then(() => mounted.forEach((_, list) => measure(list)));
    scan();
})();
