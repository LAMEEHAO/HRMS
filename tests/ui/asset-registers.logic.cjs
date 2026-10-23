const test=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const read=file=>fs.readFileSync(path.resolve(__dirname,'../..',file),'utf8');
test('workflow pages render a separate register instead of duplicate inventory and history lists',()=>{
  const view=read('Pages/Dashboard/Assets.cshtml');
  assert.match(view,/Model.WorkflowRegister[\s\S]*PartialAsync\("_AssetWorkflowRegister", Model\)/);
  assert.match(view,/Identification \/ Warranty/);
  assert.match(view,/Model.Detail!=null \|\| Model.Scoped/);
  assert.match(view,/Model.Detail != null && Model.Maintenance.Count/);
  const register=read('Pages/Dashboard/_AssetWorkflowRegister.cshtml');
  for(const text of ['Assignment & return register','Maintenance register','Custody status','Service status','Return asset','Start service','Service provider','No matching service jobs']) assert.ok(register.includes(text),text);
});
test('workflow filters paginate with independent asset and transaction statuses',()=>{
  const model=read('Pages/Dashboard/Assets.cshtml.cs');
  assert.match(model,/WorkStatus switch/);
  assert.match(model,/x.ReturnDate==null && x.ExpectedReturnDate<Today/);
  assert.match(model,/m.Status==WorkStatus/);
  assert.match(model,/m.Provider.Contains\(Provider\)/);
  assert.match(model,/PageNumber,WorkStatus,Provider,ChooseAsset,historyPage=/);
  assert.match(model,/service.CompanyAssets.AsNoTracking\(\).Where\(a=>jobAssets.Contains\(a.Id\)\)/);
});
test('row actions reuse existing permission-gated editors, and asset selection is an explicit separate view',()=>{
  const partial=read('Pages/Dashboard/_AssetWorkflowRegister.cshtml');
  assert.match(partial,/Model.Can\("asset-assignments","edit"\)/);
  assert.match(partial,/Model.Can\("asset-maintenance","edit"\)/);
  assert.match(partial,/Model.Scoped/);
  assert.doesNotMatch(partial,/method="post"/);
  for(const mode of ['return','start','complete','cancel'])assert.ok(partial.includes(`"${mode}"`));
  const view=read('Pages/Dashboard/Assets.cshtml');
  assert.match(view,/name="ChooseAsset" value="true"/);
  assert.match(view,/Select & assign/);
  assert.match(view,/Select for service/);
});
test('register styling is versioned, responsive and scoped to asset pages',()=>{
  assert.match(read('Pages/Dashboard/Assets.cshtml'),/href="~\/css\/asset-registers.css" asp-append-version="true"/);
  const css=read('wwwroot/css/asset-registers.css');
  assert.match(css,/@media \(max-width: 650px\)/);
  assert.match(css,/overflow-wrap: anywhere/);
  assert.match(css,/\.asset-page \.asset-workflow-table/);
});
test('details expose only their own workflow and master lifecycle actions live in edit mode',()=>{
  const view=read('Pages/Dashboard/Assets.cshtml');
  const details=view.slice(view.indexOf('@if (Model.Detail != null && Model.Mode == "view")'),view.indexOf('@if (Model.Section == "asset-setup")'));
  assert.match(details,/Model.Section == "assets" && Model.Can\("assets", "edit"\)/);
  for(const mode of ['AVAILABLE','ASSIGNED']) assert.match(details,new RegExp(`Model.Section == "asset-assignments" && Model.Detail.Status == "${mode}"`));
  assert.match(details,/Model.Section == "asset-maintenance" && Model.Detail.Status/);
  assert.doesNotMatch(details,/Change condition \/ retire|Remove asset|Remove unused asset/);
  const lifecycle=view.slice(view.indexOf('@if(Model.Section=="assets" && Model.Mode=="edit"'),view.indexOf('@if (Model.Detail != null && Model.Mode == "view")'));
  assert.match(lifecycle,/Model.Can\("assets","edit"\)/);
  assert.match(lifecycle,/Model.Can\("assets","delete"\)/);
  assert.match(lifecycle,/Model.Detail.Status is not \("ASSIGNED" or "UNDER_MAINTENANCE" or "DISPOSED"\)/);
  assert.match(lifecycle,/Change condition \/ retire/);
});
