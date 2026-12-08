const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const root=path.resolve(__dirname,'../..');
const view=fs.readFileSync(path.join(root,'Pages/Dashboard/EmployeeList.cshtml'),'utf8');
const model=fs.readFileSync(path.join(root,'Pages/Dashboard/EmployeeList.cshtml.cs'),'utf8');
const css=fs.readFileSync(path.join(root,'wwwroot/css/dashboard.css'),'utf8');

test('create-login form is permission-gated, uses native disclosure, and never asks for a shared password',()=>{
  const form=view.slice(view.indexOf('@if (Model.LoginCreation.Allowed)'),view.indexOf('else if (Model.CanManageLoginAccounts && Model.LoginCreation.Reason'));
  assert.match(form,/<details class="employee-create-login" open="@Model.LoginCreationOpen">/);
  assert.match(form,/method="post" asp-page-handler="CreateLogin"/);
  for(const field of ['Email','UserGroupId','ConfirmEmail'])assert.ok(form.includes(`asp-for="CreateLogin.${field}"`));
  assert.match(form,/single-use link, valid for 48 hours/);
  assert.doesNotMatch(form,/type="password"|PasswordHash|token=/);
  assert.match(form,/asp-validation-summary="All"/);assert.match(form,/asp-validation-for="CreateLogin.Email"/);
  assert.match(model,/IsTeamScope \|\| !CanManageLoginAccounts/);
});
test('login actions keep directory context and return directly to the account card',()=>{
  assert.match(view,/var recordRoutes = Model.DirectoryRoutes\(\);/);
  assert.match(view,/if \(inPopup\) recordRoutes\["popup"\] = "1";/);
  for(const handler of ['CreateLogin','UnlockLogin','ResendSetupLink','SetLoginState'])assert.match(view,new RegExp(`asp-page-handler="${handler}" asp-all-route-data="@recordRoutes"`));
  assert.match(model,/private IActionResult RedirectToLoginCard/);
  assert.match(model,/RedirectToPage\("\/Dashboard\/EmployeeList", null, routes, "employee-login"\)/);
  assert.match(model,/The account was created, but the setup email was not sent/);
});
test('account disclosure and email confirmation have focused and responsive styling',()=>{
  assert.match(css,/\.employee-create-login > summary:focus-visible/);
  assert.match(css,/\.employee-login-confirm-email input \{[^}]*flex: 0 0 17px/);
  assert.match(css,/\.employee-create-login \.company-form-grid\s*\{\s*grid-template-columns: minmax\(0, 1fr\)/);
});
