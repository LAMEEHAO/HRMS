const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const root = path.resolve(__dirname, '../..');
const read = file => fs.readFileSync(path.join(root, file), 'utf8');
const view = read('Pages/Shared/_ModuleAuditTrail.cshtml');
const css = read('wwwroot/css/module-audit-trail.css');

test('one shared read-only audit view keeps labelled filters and semantic event details', () => {
  for (const name of ['From', 'To', 'Area', 'Action', 'Actor', 'Search']) assert.ok(view.includes(`asp-for="Filter.${name}"`));
  assert.match(view, /<form method="get"/);
  assert.match(view, /<details class="audit-details"><summary aria-label=/);
  assert.match(view, /<time datetime=/);
  assert.match(view, /scope="col"/);
  assert.match(view, /scope="row"/);
  assert.doesNotMatch(view, /Html\.Raw|MetadataJson|ActionDescription|method="post"|Export CSV|Delete event/);
});

test('coverage, current-label limitations, no-match states and summary access remain explicit', () => {
  for (const text of ['Coverage notice', 'No matching events', 'No recorded events yet', 'Summaries only', 'Names are current labels', 'Outcome:', 'Recorded action code', 'Request group']) assert.ok(view.includes(text));
  assert.match(view, /Model\.Link\(result.PageNumber [+-] 1\)/);
  assert.match(view, /result.CanViewGlobal/);
});

test('audit layout uses the system theme, native keyboard details and responsive filters', () => {
  for (const text of ['--dash-blue', '--dash-surface', '--dash-ink', ':focus-visible', '@media(max-width:600px)', 'overflow-x:auto', 'min-height:44px']) assert.ok(css.includes(text));
  assert.match(view, /aria-label="@L\["Audit events"\]" tabindex="0"/);
  assert.doesNotMatch(view, /onclick=|javascript:/i);
});

test('existing Leave and Payroll URLs reuse the same viewer and do not keep the old role-only gate', () => {
  for (const file of ['Leave/LeaveSetupAudit', 'Payroll/PayrollAudit']) {
    assert.match(read(`Pages/${file}.cshtml`), /^@page\s*\n/);
    assert.match(read(`Pages/${file}.cshtml`), /partial name="_ModuleAuditTrail"/);
    assert.match(read(`Pages/${file}.cshtml.cs`), /AuditTrailPageModel/);
    assert.doesNotMatch(read(`Pages/${file}.cshtml.cs`), /Authorize\(Roles/);
  }
});

test('audit menu redirects do not send business-page scopes and audit filters require their own prefix', () => {
  const redirect = read('Pages/Dashboard/Module.cshtml.cs');
  for (const page of ['/Leave/LeaveSetupAudit', '/Payroll/PayrollAudit']) {
    assert.ok(redirect.includes(`RedirectToPage("${page}", new { roleDashboard })`));
    assert.doesNotMatch(redirect, new RegExp(`RedirectToPage\\("${page}", new \\{[^}]*scope`));
  }
  assert.match(read('Pages/Shared/AuditTrailPageModel.cs'), /BindProperty\(Name = nameof\(Filter\), SupportsGet = true\)/);
  assert.match(view, /asp-for="Filter.Scope"/);
});

test('legacy navigation migration grants nothing; KPI audit is a later catalog extension', () => {
  const sql = read('Database/119_ModuleAuditTrailNavigation.sql');
  assert.match(sql, /ApproveModuleAuditTrailNavigation/);
  assert.doesNotMatch(sql, /(?:INSERT|UPDATE|DELETE)\s+(?:INTO\s+)?dbo\.(?:role_module_permissions|audit_logs|employees|users)\b/i);
  assert.match(sql, /BEGIN TRANSACTION/);
  assert.match(sql, /ROLLBACK TRANSACTION/);
  const catalog = read('Services/AuditTrailCatalog.cs');
  assert.equal((catalog.match(/new\(\s*"/g) || []).length, 8);
  assert.doesNotMatch(sql, /appraisal-audit-trail|learning-audit-trail/);
  assert.match(catalog, /appraisal-audit-trail/);
  assert.doesNotMatch(catalog, /learning-audit-trail/);
  assert.doesNotMatch(read('Program.cs'), /119_ModuleAuditTrailNavigation/);
});
