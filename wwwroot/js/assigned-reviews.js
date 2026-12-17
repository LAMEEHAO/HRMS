(() => {
    if (window.hrmsAssignedReviews) { window.hrmsAssignedReviews(); return; }

    function attach() {
        const page = document.querySelector(".assigned-reviews");
        if (!page || page.dataset.assignedReady) return;
        page.dataset.assignedReady = "true";
        const results = page.querySelector("[data-assigned-results]");
        const form = page.querySelector("[data-assigned-form]");
        const size = page.querySelector("[data-assigned-page-size]");
        let timer;
        const loading = () => {
            if (!results) return;
            results.setAttribute("aria-busy", "true");
            clearTimeout(timer);
            timer = setTimeout(() => results.removeAttribute("aria-busy"), 5000);
        };

        form?.addEventListener("change", event => {
            if (event.target.matches("[data-assigned-apply]")) form.requestSubmit();
        });
        form?.addEventListener("submit", loading);
        size?.addEventListener("change", () => {
            const url = new URL(size.dataset.url, location.href);
            url.searchParams.set("ReviewPageSize", size.value);
            loading();
            location.assign(url);
        });

        const cards = [...page.querySelectorAll("[data-assigned-filter]")];
        const items = [...page.querySelectorAll("[data-assigned-item]")];
        if (!items.length) return;
        const empty = page.querySelector("[data-assigned-empty]");
        const table = results.querySelector(".assigned-table-wrap");
        const pagination = results.querySelector(".assigned-pagination");
        const defaultHeading = empty.querySelector("[data-assigned-empty-default]");
        const filteredHeading = empty.querySelector("[data-assigned-empty-filtered]");
        const description = empty.querySelector("p");
        cards.forEach(card => card.addEventListener("click", () => {
            const key = card.dataset.assignedFilter;
            cards.forEach(tile => tile.setAttribute("aria-pressed", String(tile === card)));
            const visible = items.filter(item => {
                item.hidden = key !== "all" && item.dataset[key] !== "true";
                return !item.hidden;
            }).length;
            table.hidden = visible === 0;
            pagination.hidden = key !== "all";
            empty.hidden = visible !== 0;
            defaultHeading.hidden = key !== "all";
            filteredHeading.hidden = key === "all";
            description.hidden = key !== "all";
        }));
    }

    window.hrmsAssignedReviews = attach;
    document.addEventListener("hrms:page-ready", attach);
    window.addEventListener("pageshow", () => document.querySelector(".assigned-reviews [data-assigned-results]")?.removeAttribute("aria-busy"));
    attach();
})();
