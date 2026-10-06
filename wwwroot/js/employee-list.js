// Employee details section navigation. The dashboard scrolls inside
// .dashboard-main, so native fragment scrolling can stop under the fixed header.
(function () {
    "use strict";

    var navigation = document.querySelector("[data-employee-profile-section-nav]:not([data-section-nav-ready])");
    if (!navigation) return;
    navigation.dataset.sectionNavReady = "true";

    var profile = navigation.closest(".employee-profile-view");
    var dashboardMain = document.querySelector(".dashboard-main");
    var reduceMotion = window.matchMedia("(prefers-reduced-motion: reduce)");

    function targetFor(link) {
        if (!link || !link.hash) return null;
        try {
            return document.getElementById(decodeURIComponent(link.hash.slice(1)));
        } catch (_) {
            return null;
        }
    }

    function select(link) {
        navigation.querySelectorAll("a[href^='#']").forEach(function (item) {
            var current = item === link;
            item.classList.toggle("is-active", current);
            if (current) item.setAttribute("aria-current", "location");
            else item.removeAttribute("aria-current");
        });

        if (link) {
            var linkCenter = link.offsetLeft + (link.offsetWidth / 2);
            var nextLeft = linkCenter - (navigation.clientWidth / 2);
            navigation.scrollTo({
                left: Math.max(0, nextLeft),
                behavior: reduceMotion.matches ? "auto" : "smooth"
            });
        }
    }

    function moveTo(link, smooth) {
        var target = targetFor(link);
        if (!target || !profile || !profile.contains(target)) return;
        select(link);

        if (!dashboardMain) {
            target.scrollIntoView({
                block: "start",
                behavior: smooth && !reduceMotion.matches ? "smooth" : "auto"
            });
            return;
        }

        var topbar = dashboardMain.querySelector(".dashboard-topbar");
        var topbarHeight = topbar ? topbar.getBoundingClientRect().height : 0;
        var navigationHeight = navigation.getBoundingClientRect().height;
        var destination = target.getBoundingClientRect().top
            - dashboardMain.getBoundingClientRect().top
            + dashboardMain.scrollTop
            - topbarHeight
            - navigationHeight
            - 18;

        dashboardMain.scrollTo({
            top: Math.max(0, destination),
            behavior: smooth && !reduceMotion.matches ? "smooth" : "auto"
        });
    }

    navigation.addEventListener("click", function (event) {
        var link = event.target.closest("a[href^='#']");
        if (!link || !navigation.contains(link) || !targetFor(link)) return;
        event.preventDefault();
        event.stopPropagation();
        window.history.replaceState(window.history.state, "", link.hash);
        moveTo(link, true);
    });

    if (window.location.hash) {
        var initial = Array.prototype.find.call(
            navigation.querySelectorAll("a[href^='#']"),
            function (link) { return link.hash === window.location.hash; });
        if (initial) window.requestAnimationFrame(function () { moveTo(initial, false); });
    }
})();
