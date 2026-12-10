const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const read = file => fs.readFileSync(path.resolve(__dirname, '../..', file), 'utf8');

test('scoped authorization stays disabled and requires explicit read-only startup readiness checks', () => {
  assert.equal(JSON.parse(read('appsettings.json')).CompanyAuthorization.Enabled, false);
  const readiness = read('Services/CompanyAuthorizationReadiness.cs');
  assert.match(readiness, /if \(!options.Value.Enabled\) return/);
  assert.match(readiness, /company_authorization_migrations/);
  assert.doesNotMatch(read('scripts/setup-database.sh'), /135_CompanyScopedAuthorization/);
});
test('company and platform memberships are separate, with legacy mapping retained only while disabled', () => {
  const model = read('Data/CompanyAuthorizationMapping.cs');
  assert.match(model, /ToTable\("user_company_roles"/);
  assert.match(model, /ToTable\("user_platform_roles"/);
  assert.match(model, /HasQueryFilter[\s\S]*AuthorizationCompanyId[\s\S]*UserCompanyAccesses/);
  assert.match(model, /CompanyAuthorizationModelCacheKeyFactory/);
  assert.match(read('Data/HrmsDbContext.Notifications.cs'), /ValidateCompanyMembershipWrites\(\)/);
});
test('migration is explicitly gated and preserves frozen legacy rows without guessing archived employee links', () => {
  const sql = read('Database/135_CompanyScopedAuthorization.sql');
  assert.match(sql, /ApproveCompanyScopedAuthorization/);
  assert.match(sql, /u.is_active=1 AND u.deleted_at IS NULL/);
  assert.match(sql, /tr_user_roles_legacy_readonly/);
  assert.match(sql, /permission_snapshot/);
  assert.doesNotMatch(sql, /DELETE\s+FROM\s+dbo\.user_roles/i);
  assert.match(sql, /already applied; memberships and permissions not reseeded/);
});
test('new company choices use existing form layout and do not silently select copy or empty', () => {
  const page = read('Pages/Dashboard/Company.cshtml');
  assert.match(page, /Model.UsesScopedAuthorization/);
  assert.match(page, /asp-for="AccessInitialization" required/);
  assert.match(page, /value="">@L\["Choose an option"\]/);
  assert.match(page, /company-form-grid/);
  assert.doesNotMatch(page, /<label class="company-status-toggle">\s*@if/);
  const init = read('Services/CompanyAccessInitialization.cs');
  assert.match(init, /ScopedAdministrationSafety.ChangeAsync/);
  assert.match(init, /copiedOtherUsers = false, copiedPlatformGrants = false/);
  assert.match(init, /Inherit global defaults/);
});
test('platform membership page reuses responsive HRMS tables, form controls and server-side handlers', () => {
  const page = read('Pages/Dashboard/PlatformMemberships.cshtml');
  for (const component of ['breadcrumb', 'page-heading company-page-heading', 'company-table-wrap', 'company-form-grid', 'dashboard-button company-primary-button']) assert.ok(page.includes(component));
  assert.match(page, /asp-page-handler="Save"/);
  assert.match(page, /asp-page-handler="Remove"/);
  assert.match(page, /No matching platform memberships/);
  assert.doesNotMatch(page, /style="/);
});
test('page and middleware checks agree on global versus company scopes including POSTed scope selection', () => {
  const middleware = read('Services/DatabaseNavigationAccessMiddleware.cs');
  assert.match(middleware, /ReadFormAsync/);
  for (const slug of ['system-parameter-global', 'system-parameter-company', 'platform-access-rights', 'platform-memberships']) assert.ok(middleware.includes(slug));
  const editor = read('Pages/Dashboard/AccessRightSetup.cshtml');
  assert.match(editor, /name="EditorScope" value="@Model.EditorScope"/);
  const paramsModel = read('Pages/Dashboard/SystemParameterSetup.cshtml.cs');
  assert.match(paramsModel, /system-parameter-global/);
  assert.match(paramsModel, /system-parameter-company/);
  assert.doesNotMatch(paramsModel, /DEFAULT_NEW_USER_PASSWORD|SaveDefaultPassword/);
  assert.doesNotMatch(read('Pages/Dashboard/SystemParameterSetup.cshtml'), /DEFAULT_NEW_USER_PASSWORD|edit-default-password/);
});
test('new model has no administrative bypass and permission caching cannot retain revoked rights', () => {
  const nav = read('Services/NavigationPermissionService.cs');
  assert.match(nav, /if \(db.CompanyAuthorizationEnabled\) return false/);
  assert.match(nav, /SystemRoleCodes => db.CompanyAuthorizationEnabled \? \[\]/);
  assert.match(nav, /RequestPermissionSnapshot.Key\(user, cacheSignal.Version, db.CompanyAuthorizationEnabled\)/);
  assert.match(nav, /navigation:v\{cacheSignal.Version\}/);
  assert.match(nav, /platformRoleIds.Contains\(x.RoleId\)/);
});

test('platform permissions keep their own URL, title, sidebar item and form destinations', () => {
  const view = read('Pages/Dashboard/AccessRightSetup.cshtml');
  assert.match(view, /permissionEditor:regex\(\^\(access-right-setup\|platform-access-rights\)\$\)/);
  assert.match(view, /ViewData\["Title"\] = Model\.PageTitle/);
  assert.match(view, /ViewData\["CurrentModule"\] = Model\.CurrentModuleSlug/);
  assert.match(view, /<strong>@Model\.PageTitle<\/strong>/);
  assert.equal((view.match(/asp-route-permissionEditor="@Model\.CurrentModuleSlug"/g) || []).length, 4);
  const model = read('Pages/Dashboard/AccessRightSetup.cshtml.cs');
  assert.match(model, /RouteData\.Values\["permissionEditor"\]/);
  assert.match(model, /permissionEditor = CurrentModuleSlug/g);
  assert.match(read('Services/DatabaseNavigationAccessMiddleware.cs'), /RouteValues\["permissionEditor"\]/);
  assert.doesNotMatch(read('Pages/Dashboard/Module.cshtml.cs'), /roleDashboard, EditorScope = "platform"/);
});
