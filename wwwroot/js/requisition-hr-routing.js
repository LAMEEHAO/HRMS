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
        panel.querySelector("[data-hr-reviewer]").textContent = t("Checking assignment…");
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
            if (data.step1GroupName) {
                const s1 = document.querySelector("[data-step1-group]");
                if (s1) s1.textContent = data.step1GroupName;
            }
            if (data.step2GroupName) {
                const s2 = document.querySelector("[data-step2-group]");
                if (s2) s2.textContent = data.step2GroupName;
                const s2g = document.querySelector("[data-step2-group-name]");
                if (s2g) s2g.textContent = data.step2GroupName;
            }
            if (data.managementName) {
                const s2r = document.querySelector("[data-step2-reviewer]");
                if (s2r) s2r.textContent = data.managementName;
            }
        } catch (error) {
            if (error.name === "AbortError" || !panel.isConnected) return;
            panel.querySelector("[data-hr-reviewer]").textContent = t("Assignment unavailable");
            issue.textContent = t("Unable to check the route. Retry selecting the position. Submission always verifies the route server-side.");
        }
    });
})();
