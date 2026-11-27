const { test } = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");

const root = path.join(__dirname, "../..");
const read = (p) => fs.readFileSync(path.join(root, p), "utf8");
const reorder = require(path.join(root, "wwwroot/js/job-grade-reorder.js"));

test("Job Grade view provides Active/Archived tabs, Archive/Restore actions, and drag-reorder hooks", () => {
    const view = read("Pages/Dashboard/JobGrade.cshtml");
    const model = read("Pages/Dashboard/JobGrade.cshtml.cs");

    assert.match(view, /class="job-grade-view-tabs"/);
    assert.match(view, /asp-route-view="archived"/);
    assert.match(view, /data-job-grade-reorder-list/);
    assert.match(view, /data-job-grade-reorder-form/);
    assert.match(view, /data-drag-handle/);
    assert.match(view, /data-row-version-input/);
    assert.match(view, /job-grade-reorder\.js/);
    assert.match(view, /L\["Archive"\]/);
    assert.match(view, /L\["Restore"\]/);

    assert.match(model, /OnPostReorderAsync/);
    assert.match(model, /public bool IsArchivedView/);
    assert.match(model, /public bool CanReorder/);
    assert.match(model, /HrMasterConcurrency\.Apply\(db\.Entry\(grade\), submittedVersion\)/);
});

test("drop position and reorder id calculations place dragged rows accurately", () => {
    assert.equal(reorder.getDropPosition(10, { top: 0, height: 40 }), "before");
    assert.equal(reorder.getDropPosition(25, { top: 0, height: 40 }), "after");

    assert.deepEqual(
        reorder.computeReorderedIds([1, 2, 3, 4], 4, 2, "before"),
        [1, 4, 2, 3]
    );
    assert.deepEqual(
        reorder.computeReorderedIds([1, 2, 3, 4], 1, 3, "after"),
        [2, 3, 1, 4]
    );
    assert.deepEqual(
        reorder.computeReorderedIds([1, 2, 3], 2, 2, "before"),
        [1, 2, 3]
    );
});

test("preview level calculation preserves starting level for paginated slices and syncs DOM state", () => {
    assert.deepEqual(
        reorder.computePreviewLevels([{ gradeLevel: 3 }, { gradeLevel: 1 }, { gradeLevel: 2 }]),
        [1, 2, 3]
    );
    assert.deepEqual(
        reorder.computePreviewLevels([{ gradeLevel: 12 }, { gradeLevel: 11 }, { gradeLevel: 13 }]),
        [11, 12, 13]
    );

    const makeRow = (id, level, version) => {
        const chip = { textContent: String(level) };
        const input = { value: version };
        return {
            dataset: { gradeId: String(id), gradeLevel: String(level), rowVersion: version },
            querySelector: (sel) => (sel === "[data-grade-level-chip]" ? chip : sel === "[data-row-version-input]" ? input : null),
            _chip: chip,
            _input: input
        };
    };

    const rows = [makeRow(10, 2, "oldA"), makeRow(11, 1, "oldB")];
    reorder.applyGradeUpdates(rows, [
        { id: 10, gradeLevel: 1, rowVersion: "newA" },
        { id: 11, gradeLevel: 2, rowVersion: "newB" }
    ]);

    assert.equal(rows[0].dataset.gradeLevel, "1");
    assert.equal(rows[0].dataset.rowVersion, "newA");
    assert.equal(rows[0]._chip.textContent, "1");
    assert.equal(rows[0]._input.value, "newA");
    assert.equal(rows[1].dataset.gradeLevel, "2");
    assert.equal(rows[1]._input.value, "newB");
});

test("all Job Grade Razor and C# localization keys are translated in zh-CN and ms", () => {
    const files = ["Pages/Dashboard/JobGrade.cshtml", "Pages/Dashboard/JobGrade.cshtml.cs"];
    const keys = new Set();
    for (const f of files) {
        for (const m of read(f).matchAll(/(?:L\[|Loc\.T\()"([^"]+)"/g)) {
            keys.add(m[1]);
        }
    }

    for (const lang of ["zh-CN", "ms"]) {
        const dir = path.join(root, "Resources/i18n", lang);
        const all = {};
        for (const file of fs.readdirSync(dir).filter((name) => name.endsWith(".json"))) {
            Object.assign(all, JSON.parse(fs.readFileSync(path.join(dir, file), "utf8")));
        }
        const missing = [...keys].filter((k) => !(k in all) || !String(all[k]).trim());
        assert.deepEqual(missing, [], `Missing ${lang} translations for Job Grade: ${missing.join(", ")}`);
    }
});
