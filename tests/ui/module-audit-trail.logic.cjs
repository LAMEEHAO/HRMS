const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const root = path.resolve(__dirname, '../..');
const read = file => fs.readFileSync(path.join(root, file), 'utf8');
const view = read('Pages/Shared/_ModuleAuditTrail.cshtml');
const css = read('wwwroot/css/module-audit-trail.css');

const details = read('Pages/Shared/_AuditTrailEventDetails.cshtml');
const script = read('wwwroot/js/module-audit-trail.js');

test('the shared audit view uses the existing GET filters and renders only permitted change details', () => {
  for (const name of ['From', 'To', 'Area', 'Action', 'Actor', 'Search']) assert.ok(view.includes(`asp-for="Filter.${name}"`));
  assert.match(view, /<form method="get"/);
  assert.match(view, /<dialog class="audit-drawer"/);
  assert.match(view, /<time datetime=/);
  assert.match(view, /scope="col"/);
  assert.match(details, /scope="row"/);
  assert.match(details, /row\.Changes/);
  assert.doesNotMatch(view + details, /Html\.Raw|MetadataJson|ActionDescription|method="post"|Delete event/);
});

test('coverage, company scope, permission messaging and pagination remain explicit', () => {
  for (const text of ['Coverage notice', 'No events match these filters', 'No recorded events yet', 'Summaries only', 'Names are current labels']) assert.ok(view.includes(text));
  for (const text of ['Recorded action code', 'Request group', 'Sensitive change details require View sensitive permission']) assert.ok(details.includes(text));
  assert.match(view, /Model\.Link\(result.PageNumber [+-] 1\)/);
  assert.match(view, /result.CanViewGlobal/);
});

test('the audit view uses theme tokens, native modal focus and reduced motion', () => {
  for (const text of ['--dash-blue', '--dash-surface', '--dash-ink', ':focus-visible', 'prefers-reduced-motion', 'overflow-x:auto']) assert.ok(css.includes(text));
  assert.match(view, /aria-label="@L\["Audit events"\]" tabindex="0"/);
  assert.match(script, /dialog\.showModal\(\)/);
  assert.match(script, /AbortController/);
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

test('LMS and Platform audit trails reuse the shared module audit trail design and script', () => {
  const lmsAudit = read('Pages/Learning/Audit.cshtml');
  const sharedLibrary = read('Pages/Learning/SharedLibrary.cshtml');
  const platformAuditTab = sharedLibrary.slice(sharedLibrary.lastIndexOf('else if (Model.CurrentTab == "audit"'));
  const sharedBody = read('Pages/Shared/_LearningAuditTrailBody.cshtml');
  for (const section of [lmsAudit, platformAuditTab]) {
    assert.match(section, /href="~\/css\/module-audit-trail\.css" asp-append-version="true"/);
    assert.match(section, /src="~\/js\/module-audit-trail\.js" asp-append-version="true"/);
    assert.match(section, /data-audit-trail/);
    assert.match(section, /<partial name="_LearningAuditTrailBody"/);
    assert.doesNotMatch(section, /onclick=|javascript:/i);
  }
  assert.match(sharedBody, /<dialog class="audit-drawer"/);
  assert.match(sharedBody, /_AuditTrailEventDetails/);
  assert.match(sharedBody, /data-audit-form/);
  assert.doesNotMatch(sharedBody, /Html\.Raw|MetadataJson|ActionDescription|onclick=/);
});

test('leave Change History opens the audit page directly from the sidebar', () => {
  const layout = read('Pages/Shared/_DashboardLayout.cshtml');
  assert.match(layout, /"leave-setup-audit"\s*=>\s*"\/Leave\/LeaveSetupAudit"/);
  assert.ok(layout.includes('data-smooth-navigation="@(item.Slug == "leave-setup-audit" ? "off" : null)"'));
});
