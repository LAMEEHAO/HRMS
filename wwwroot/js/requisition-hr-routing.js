(() => {
    if (window.__hrmsHrRoutingBound) return;
    window.__hrmsHrRoutingBound = true;
    let pending;
    document.addEventListener("change", async event => {
        if (!event.target.matches?.('[name="Input.PositionId"]')) return;
        const panel = document.querySelector("[data-hr-assignment]");
        if (!panel) return;
        pending?.abort();
        const controller = pending = new AbortController();
        panel.querySelector("[data-hr-reviewer]").textContent = "Checking assignment…";
        const issue = panel.querySelector("[data-hr-route-issue]");
        issue.textContent = "";
        try {
            const url = new URL(window.location.href);
            url.searchParams.set("handler", "HrAssignment");
            url.searchParams.set("positionId", event.target.value || "0");
            const response = await fetch(url, { credentials: "same-origin", signal: controller.signal, headers: { Accept: "application/json" } });
            if (!response.ok) throw new Error("Assignment unavailable");
            const data = await response.json();
            if (!panel.isConnected || controller.signal.aborted) return;
            panel.querySelector("[data-hr-reviewer]").textContent = data.reviewerName;
            panel.querySelector("[data-hr-company]").textContent = data.companyName;
            issue.textContent = data.issue || "";
        } catch (error) {
            if (error.name === "AbortError" || !panel.isConnected) return;
            panel.querySelector("[data-hr-reviewer]").textContent = "Assignment unavailable";
            issue.textContent = "Unable to check the route. Retry selecting the position. Submission always verifies the route server-side.";
        }
    });
})();
