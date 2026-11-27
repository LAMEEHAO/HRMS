(() => {
    "use strict";

    function getDropPosition(clientY, rect) {
        if (!rect || typeof rect.top !== "number" || typeof rect.height !== "number" || rect.height <= 0) {
            return "after";
        }
        return clientY < rect.top + rect.height / 2 ? "before" : "after";
    }

    function computeReorderedIds(ids, draggedId, targetId, position) {
        const list = Array.from(ids);
        const fromIndex = list.indexOf(draggedId);
        const targetIndex = list.indexOf(targetId);
        if (fromIndex === -1 || targetIndex === -1 || draggedId === targetId) {
            return list;
        }
        const [moved] = list.splice(fromIndex, 1);
        const nextTargetIndex = list.indexOf(targetId);
        const insertIndex = position === "before" ? nextTargetIndex : nextTargetIndex + 1;
        list.splice(insertIndex, 0, moved);
        return list;
    }

    function computePreviewLevels(rows) {
        const numericLevels = rows
            .map((row) => Number(row.dataset?.gradeLevel ?? row.gradeLevel))
            .filter((value) => Number.isFinite(value) && value > 0);
        const startLevel = numericLevels.length === rows.length ? Math.min(...numericLevels) : 1;
        return rows.map((_, idx) => startLevel + idx);
    }

    function applyGradeUpdates(rows, updatedGrades) {
        if (!Array.isArray(updatedGrades)) return;
        const byId = new Map(updatedGrades.map((g) => [String(g.id), g]));
        rows.forEach((row) => {
            const match = byId.get(String(row.dataset.gradeId));
            if (!match) return;
            row.dataset.gradeLevel = String(match.gradeLevel);
            row.dataset.rowVersion = match.rowVersion;
            const chip = row.querySelector("[data-grade-level-chip]");
            if (chip) chip.textContent = String(match.gradeLevel);
            const versionInput = row.querySelector("[data-row-version-input]");
            if (versionInput) versionInput.value = match.rowVersion;
        });

        if (typeof document !== "undefined") {
            const editIdInput = document.getElementById("Input_Id");
            if (editIdInput && byId.has(String(editIdInput.value))) {
                const match = byId.get(String(editIdInput.value));
                const editLevelInput = document.getElementById("Input_GradeLevel");
                const editVersionInput = document.getElementById("Input_RowVersion");
                if (editLevelInput) editLevelInput.value = String(match.gradeLevel);
                if (editVersionInput) editVersionInput.value = match.rowVersion;
            }
        }
    }

    function initJobGradeReorder() {
        const tbody = document.querySelector("[data-job-grade-reorder-list='true']");
        const form = document.querySelector("[data-job-grade-reorder-form]");
        if (!tbody || !form || tbody.dataset.reorderBound === "1") return;
        tbody.dataset.reorderBound = "1";

        const table = tbody.closest("table");
        const statusEl = document.querySelector("[data-reorder-status]");
        const tokenInput = form.querySelector("input[name='__RequestVerificationToken']");
        let draggedRow = null;
        let saving = false;
        let clearStatusTimer = null;

        const getRows = () => Array.from(tbody.querySelectorAll("tr[data-grade-id]"));

        const showStatus = (kind, text) => {
            if (!statusEl) return;
            if (clearStatusTimer) {
                window.clearTimeout(clearStatusTimer);
                clearStatusTimer = null;
            }
            statusEl.hidden = !text;
            statusEl.textContent = text || "";
            statusEl.className = "job-grade-reorder-status" + (kind ? ` is-${kind}` : "");
            if (kind === "saved") {
                clearStatusTimer = window.setTimeout(() => {
                    statusEl.hidden = true;
                }, 3200);
            }
        };

        const clearDropClasses = () => {
            getRows().forEach((row) => {
                row.classList.remove("drag-over-above", "drag-over-below");
            });
        };

        const updatePreviewBadges = (rows) => {
            const levels = computePreviewLevels(rows);
            rows.forEach((row, index) => {
                const chip = row.querySelector("[data-grade-level-chip]");
                if (chip) chip.textContent = String(levels[index]);
            });
        };

        const restoreSnapshot = (snapshot) => {
            snapshot.forEach(({ row, level }) => {
                tbody.appendChild(row);
                row.dataset.gradeLevel = level;
                const chip = row.querySelector("[data-grade-level-chip]");
                if (chip) chip.textContent = level;
            });
        };

        const persistOrder = async (snapshot) => {
            const rows = getRows();
            const unchanged =
                snapshot.length === rows.length &&
                snapshot.every((entry, idx) => entry.row === rows[idx]);
            if (unchanged) return;

            saving = true;
            table?.classList.add("is-saving");
            updatePreviewBadges(rows);
            showStatus("saving", tbody.dataset.savingText || "Saving grade order...");

            const items = rows.map((row) => ({
                id: Number(row.dataset.gradeId),
                rowVersion: row.dataset.rowVersion || ""
            }));

            try {
                const headers = {
                    "Content-Type": "application/json",
                    "Accept": "application/json",
                    "X-Requested-With": "XMLHttpRequest"
                };
                if (tokenInput?.value) {
                    headers["RequestVerificationToken"] = tokenInput.value;
                }

                const response = await fetch(form.action, {
                    method: "POST",
                    headers,
                    body: JSON.stringify({ items })
                });

                let payload = null;
                try {
                    payload = await response.json();
                } catch {
                    payload = null;
                }

                if (!response.ok || !payload?.ok) {
                    restoreSnapshot(snapshot);
                    showStatus("error", payload?.message || tbody.dataset.errorText || "Could not save the new grade order.");
                    return;
                }

                applyGradeUpdates(rows, payload.grades);
                showStatus("saved", payload.message || tbody.dataset.savedText || "Grade levels updated.");
            } catch {
                restoreSnapshot(snapshot);
                showStatus("error", tbody.dataset.errorText || "Could not save the new grade order.");
            } finally {
                saving = false;
                table?.classList.remove("is-saving");
            }
        };

        tbody.addEventListener("dragstart", (event) => {
            if (saving) {
                event.preventDefault();
                return;
            }
            const interactive = event.target?.closest?.("a, button:not([data-drag-handle]), input, select, textarea, summary, details");
            if (interactive) {
                event.preventDefault();
                return;
            }
            const row = event.target?.closest?.("tr[data-grade-id]");
            if (!row) return;
            draggedRow = row;
            row.classList.add("is-dragging");
            if (event.dataTransfer) {
                event.dataTransfer.effectAllowed = "move";
                event.dataTransfer.setData("text/plain", row.dataset.gradeId || "");
            }
        });

        tbody.addEventListener("dragover", (event) => {
            if (!draggedRow || saving) return;
            const targetRow = event.target?.closest?.("tr[data-grade-id]");
            if (!targetRow || targetRow === draggedRow) {
                clearDropClasses();
                return;
            }
            event.preventDefault();
            if (event.dataTransfer) event.dataTransfer.dropEffect = "move";
            const position = getDropPosition(event.clientY, targetRow.getBoundingClientRect());
            clearDropClasses();
            targetRow.classList.add(position === "before" ? "drag-over-above" : "drag-over-below");
        });

        tbody.addEventListener("dragleave", (event) => {
            if (!tbody.contains(event.relatedTarget)) {
                clearDropClasses();
            }
        });

        tbody.addEventListener("drop", async (event) => {
            if (!draggedRow || saving) return;
            event.preventDefault();
            const targetRow = event.target?.closest?.("tr[data-grade-id]");
            const activeRow = draggedRow;
            clearDropClasses();
            activeRow.classList.remove("is-dragging");
            draggedRow = null;

            if (!targetRow || targetRow === activeRow) return;

            const snapshot = getRows().map((row) => ({
                row,
                level: row.dataset.gradeLevel || ""
            }));
            const position = getDropPosition(event.clientY, targetRow.getBoundingClientRect());
            if (position === "before") {
                tbody.insertBefore(activeRow, targetRow);
            } else {
                tbody.insertBefore(activeRow, targetRow.nextSibling);
            }

            await persistOrder(snapshot);
        });

        tbody.addEventListener("dragend", () => {
            if (draggedRow) {
                draggedRow.classList.remove("is-dragging");
                draggedRow = null;
            }
            clearDropClasses();
        });

        tbody.addEventListener("keydown", async (event) => {
            if (saving) return;
            const handle = event.target?.closest?.("[data-drag-handle]");
            if (!handle) return;
            if (event.key !== "ArrowUp" && event.key !== "ArrowDown") return;

            const row = handle.closest("tr[data-grade-id]");
            if (!row) return;
            const rows = getRows();
            const index = rows.indexOf(row);
            const targetIndex = event.key === "ArrowUp" ? index - 1 : index + 1;
            if (targetIndex < 0 || targetIndex >= rows.length) return;

            event.preventDefault();
            const snapshot = rows.map((item) => ({
                row: item,
                level: item.dataset.gradeLevel || ""
            }));

            if (event.key === "ArrowUp") {
                tbody.insertBefore(row, rows[targetIndex]);
            } else {
                tbody.insertBefore(row, rows[targetIndex].nextSibling);
            }
            handle.focus();
            await persistOrder(snapshot);
        });
    }

    if (typeof module !== "undefined" && module.exports) {
        module.exports = {
            getDropPosition,
            computeReorderedIds,
            computePreviewLevels,
            applyGradeUpdates
        };
        return;
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initJobGradeReorder, { once: true });
    } else {
        initJobGradeReorder();
    }
})();
