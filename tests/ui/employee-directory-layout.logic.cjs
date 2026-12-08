const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const root=path.resolve(__dirname,'../..');
const view=fs.readFileSync(path.join(root,'Pages/Dashboard/EmployeeList.cshtml'),'utf8');
const identity=fs.readFileSync(path.join(root,'Pages/Dashboard/_DirectoryLoginIdentity.cshtml'),'utf8');
const model=fs.readFileSync(path.join(root,'Pages/Dashboard/EmployeeList.cshtml.cs'),'utf8');
const css=fs.readFileSync(path.join(root,'wwwroot/css/employee-directory.css'),'utf8');

test('directory separates employment views from neutral login badges',()=>{
  for(const label of ['Current employees','Former / inactive','Total employees','Login access','Not enabled'])assert.ok((view+model).includes(label));
  assert.match(view,/aria-label="@L\["Employee directory views"\]"/);
  assert.match(view,/aria-current=/);
  assert.match(identity,/employee-login-badge @Model.LoginAccessStyle/);
  assert.match(view,/Staff records do not require a login account/);
});
test('the filters panel retains every existing filter',()=>{
  assert.match(view,/aria-controls="directory-advanced-filters"/);
  assert.match(view,/id="directory-advanced-filters" data-directory-filter-panel/);
  for(const filter of ['BranchFilter','DepartmentFilter','PositionFilter','JobGradeFilter','EmploymentTypeFilter','Status','ConfirmationDue','LoginAccess','DirectoryView'])assert.ok(view.includes(`asp-for="${filter}"`));
  assert.match(css,/\.employee-directory-search-row/);assert.match(css,/\.directory-filter-fields/);
  assert.match(css,/:focus-visible/);
});
test('paging, profile return and actual PDF handler preserve the selected directory state',()=>{
  assert.match(view,/asp-page-handler="ExportPdf"/);assert.match(view,/data-directory-export/);
  assert.ok((view.match(/asp-all-route-data="@Model.DirectoryRoutes/g)||[]).length>=6);
  assert.match(view,/DirectoryRoutes\(view.Key, 1\)/);
  assert.match(view,/aria-label="@L\["Previous page"\]"/);assert.match(view,/aria-label="@L\["Next page"\]"/);
  assert.match(model,/DirectoryView, LoginAccess/);
});
