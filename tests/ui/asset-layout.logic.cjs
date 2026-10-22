const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const read = file => fs.readFileSync(path.resolve(__dirname, '../..', file), 'utf8');

test('all shared asset pages load the established versioned stylesheet after the layout styles', () => {
  const view = read('Pages/Dashboard/Assets.cshtml');
  assert.match(view, /Layout\s*=\s*"_DashboardLayout"/);
  assert.match(view, /<link rel="stylesheet" href="~\/css\/assets\.css" asp-append-version="true"\s*\/>/);
  assert.ok(view.indexOf('href="~/css/assets.css"') < view.indexOf('class="company-page setup-page asset-page"'));
  assert.equal((view.match(/href="~\/css\/assets\.css"/g) || []).length, 1);
  for (const section of ['asset-dashboard', 'assets', 'asset-assignments', 'asset-maintenance', 'asset-setup'])
    assert.ok(view.includes(`Model.Section == "${section}"`));
});

test('asset styling retains its existing cards, form alignment, table actions and responsive layout', () => {
  const css = read('wwwroot/css/assets.css');
  for (const selector of ['.asset-stats', '.asset-filters', '.asset-page .company-form-grid', '.asset-detail-grid',
    '.asset-table-wrap', '.asset-inline-actions', '.asset-form-actions', '.asset-pagination', '.asset-timeline'])
    assert.ok(css.includes(selector), selector);
  assert.match(css, /grid-template-columns:\s*repeat\(4, minmax\(0, 1fr\)\)/);
  assert.match(css, /grid-template-columns:\s*repeat\(12, minmax\(0, 1fr\)\)/);
  assert.match(css, /@media/);
  assert.match(css, /:focus-visible/);
  for (const token of ['--dash-border', '--dash-ink', '--dash-surface', '--dash-blue']) assert.ok(css.includes(token));
});

test('exit clearance and audit keep their existing dedicated styling', () => {
  const clearance = read('Pages/Dashboard/AssetExitClearance.cshtml');
  assert.match(clearance, /href="~\/css\/assets\.css" asp-append-version="true"/);
  assert.match(clearance, /href="~\/css\/asset-clearance\.css" asp-append-version="true"/);
  assert.match(read('Pages/Shared/_ModuleAuditTrail.cshtml'), /href="~\/css\/module-audit-trail\.css" asp-append-version="true"/);
});
