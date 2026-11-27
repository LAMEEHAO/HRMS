const { test } = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");

const root = path.join(__dirname, "../..");
const read = (p) => fs.readFileSync(path.join(root, p), "utf8");

test("Branch / Site view provides Active/Archived tabs and Archive/Restore row actions", () => {
    const view = read("Pages/Dashboard/BranchSite.cshtml");
    const model = read("Pages/Dashboard/BranchSite.cshtml.cs");

    assert.match(view, /class="job-grade-view-tabs"/);
    assert.match(view, /asp-route-view="archived"/);
    assert.match(view, /L\["Archive"\]/);
    assert.match(view, /L\["Restore"\]/);
    assert.match(view, /L\["No archived branches or sites"\]/);

    assert.match(model, /public bool IsArchivedView/);
    assert.match(model, /allSites\.Where\(site => IsArchivedView \? !site\.IsActive : site\.IsActive\)/);
});

test("all Branch / Site Razor and C# localization keys are translated in zh-CN and ms", () => {
    const files = ["Pages/Dashboard/BranchSite.cshtml", "Pages/Dashboard/BranchSite.cshtml.cs"];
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
        assert.deepEqual(missing, [], `Missing ${lang} translations for Branch / Site: ${missing.join(", ")}`);
    }
});
