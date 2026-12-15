const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const root=path.resolve(__dirname,'../..');
const read=file=>fs.readFileSync(path.join(root,file),'utf8');

test('company cards show access context without duplicating the header workspace switcher',()=>{
  const view=read('Pages/Shared/_CompanyBrowse.cshtml');
  assert.doesNotMatch(view,/Open workspace|Open dashboard|asp-page="\/ChooseCompany"|method="post"|name="companyId"/);
  assert.match(view,/Current company/);
  assert.match(view,/Access assigned/);
  assert.match(view,/Not assigned/);
  assert.match(view,/data-company-logo-image/);
  assert.match(view,/data-company-initials/);
  assert.match(view,/referrerpolicy="no-referrer"/);
  assert.match(view,/company-choice.js/);
  assert.match(read('wwwroot/css/company-browse.css'),/object-fit:\s*contain/);
  assert.match(read('wwwroot/css/company-browse.css'),/@media\(max-width:650px\)/);
});
test('sidebar profile menu opens the original selector and authorized management is consolidated into My Companies',()=>{
  const layout=read('Pages/Shared/_DashboardLayout.cshtml');
  const profile=read('Pages/Shared/_DashboardProfileDropdown.cshtml');
  assert.match(profile, /class="sb-account-action"\s+asp-page="\/ChooseCompany"\s+asp-route-returnUrl=/);
  assert.doesNotMatch(layout,/myCompaniesAvailable/);
  const mine=read('Pages/Dashboard/MyCompanies.cshtml');
  assert.doesNotMatch(mine,/Switch company|asp-page="\/ChooseCompany"/);
  assert.doesNotMatch(mine,/company chip in the header/);
  assert.match(mine,/Model.CanCreateCompany/);
  assert.match(mine,/asp-route-mode="add"/);
  const cards=read('Pages/Shared/_CompanyBrowse.cshtml');
  assert.match(cards,/!Model.Directory && c.IsAssigned && Model.CanViewCompany/);
  assert.match(cards,/Model.CanEditCompany/);
  assert.match(cards,/asp-route-mode="edit"/);
  const placement=read('Database/131_CompanyBrowseHrSetup.sql');
  assert.match(placement,/parent_module_id=@hr/);
  assert.doesNotMatch(placement,/DELETE\s|INSERT\s+dbo\.(?:role_module_permissions|user_company_access)/i);
});
test('company controls have complete theme-aware styling instead of native button and input defaults',()=>{
  const css=read('wwwroot/css/company-browse.css');
  const buttons=css.match(/\.company-browse \.dashboard-button\s*\{([^}]+)\}/)?.[1];
  assert.ok(buttons);
  for(const rule of [/appearance:none/,/border:1px solid transparent/,/background:var\(--dash-blue-dark/,/color:light-dark\(#fff,/,/gap:9px/,/min-height:46px/,/border-radius:12px/]) assert.match(buttons,rule);
  const input=css.match(/\.company-browse-filters \.dashboard-input\s*\{([^}]+)\}/)?.[1];
  assert.ok(input);
  for(const rule of [/border:1px solid var\(--dash-border/,/border-radius:12px/,/font-weight:400/,/background:var\(--dash-surface/]) assert.match(input,rule);
  assert.match(css,/\.dashboard-input:focus\s*\{/);
  assert.match(css,/prefers-reduced-motion:reduce/);
  assert.match(css,/\.company-browse-filter-actions \.dashboard-button \{ flex:1/);
  assert.doesNotMatch(css,/var\(--dash-accent,/); // undefined in the theme catalogue
  const cards=read('Pages/Shared/_CompanyBrowse.cshtml');
  assert.match(cards,/company-browse-input-wrap/);
  assert.match(cards,/<select class="dashboard-input" name="Status">/);
  assert.match(read('Pages/Shared/_DashboardLayout.cshtml'),/href="~\/css\/select-controls\.css"/);
  const mine=read('Pages/Dashboard/MyCompanies.cshtml');
  assert.match(mine,/<span>@L\["Add company"\]<\/span>/);
});
test('global directory has its own explicit permission and no company-access mutation',()=>{
  const access=read('Services/CompanyBrowseAccess.cs');
  assert.match(access,/p.CompanyId == null && p.CanView/);
  assert.match(access,/r.ValidFrom <= today/);
  const browse=read('Services/CompanyBrowseService.cs');
  assert.match(browse,/if \(!directory\) query = query.Where\(c => assigned.Contains\(c.Id\)\)/);
  assert.doesNotMatch(browse,/SaveChanges|UserCompanyAccesses.Add|RegistrationNumber|BasicSalary/);
});
test('both pages have direct URL checks, reject writes and preserve search/status while paging',()=>{
  for(const name of ['CompanyDirectory','MyCompanies']){
    const model=read(`Pages/Dashboard/${name}.cshtml.cs`);
    assert.match(model,/\[Authorize\]/);
    assert.match(model,/OnPost\(\) => StatusCode\(405\)/);
  }
  const cards=read('Pages/Shared/_CompanyBrowse.cshtml');
  for(const name of ['Search','Status','PageNumber']) assert.match(cards,new RegExp(`asp-route-${name}=`));
});
test('migration registers two read-only pages without assigning directory grants or company membership',()=>{
  const sql=read('Database/129_CompanyBrowsePages.sql');
  assert.match(sql,/ApproveCompanyBrowsePages/);
  assert.match(sql,/INSERT dbo.modules/);
  assert.doesNotMatch(sql,/INSERT\s+(?:INTO\s+)?dbo\.(?:role_module_permissions|user_company_access)/i);
  assert.match(sql,/COMMIT TRANSACTION/);
  assert.match(sql,/ROLLBACK TRANSACTION/);
});
