// Keep the section links usable as regular anchors before the employee profile initializes.
(function () {
    "use strict";

    const navigation = document.querySelector("[data-employee-profile-section-nav]:not([data-section-nav-ready])");
    if (!navigation) return;
    navigation.dataset.sectionNavReady = "true";

    const profile = navigation.closest(".employee-profile-view");
    const links = [...navigation.querySelectorAll("a[href^='#']")];
    const cards = [...profile.querySelectorAll(".employee-profile-card")];
    const more = navigation.querySelector(".profile-more-tabs");
    const moreLabel = more.querySelector("[data-profile-more-label]");
    const defaultMoreLabel = moreLabel.textContent;
    const reveal = profile.querySelector("[data-sensitive-reveal-form]");
    const pathname = location.pathname;
    const search = location.search;

    function select(hash) {
        const link = links.find(item => item.hash === hash)
            ?? links.find(item => item.hash === "#" + navigation.dataset.defaultSection)
            ?? links[0];
        if (!link) return;
        links.forEach(item => {
            if (item === link) item.setAttribute("aria-current", "page");
            else item.removeAttribute("aria-current");
        });
        cards.forEach(card => { card.hidden = "#" + card.id !== link.hash; });
        moreLabel.textContent = more.contains(link) ? link.textContent.trim() : defaultMoreLabel;
        if (reveal) {
            const action = new URL(reveal.action);
            action.hash = link.hash;
            reveal.action = action;
        }
    }

    navigation.addEventListener("click", event => {
        const link = event.target.closest("a[href^='#']");
        if (!links.includes(link) || event.button || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
        event.preventDefault();
        event.stopPropagation();
        select(link.hash);
        window.history.replaceState(window.history.state, "", link.hash);
        if (more.open) {
            more.open = false;
            more.querySelector("summary").focus({ preventScroll: true });
        }
    });

    function syncHash() {
        if (!profile.isConnected || location.pathname !== pathname || location.search !== search) return;
        select(location.hash);
    }

    const events = new AbortController();
    window.addEventListener("hashchange", syncHash, { signal: events.signal });
    document.addEventListener("hrms:page-ready", () => {
        if (!profile.isConnected) events.abort();
    }, { signal: events.signal });
    syncHash();
})();
