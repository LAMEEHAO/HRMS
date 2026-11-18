const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const root=path.resolve(__dirname,'../..');
const view=fs.readFileSync(path.join(root,'Pages/Dashboard/Recruitment.cshtml'),'utf8');

test('table View and Edit icons retain record-specific routes, labels and tooltips',()=>{
  const actions=[...view.matchAll(/<a class="[^"]*recruitment-table-action"[^>]*>[\s\S]*?<\/a>/g)].map(m=>m[0]);
  assert.equal(actions.length,2);
  for(const [i,action] of actions.entries()){
    const label=i===0?'View':'Edit';
    assert.ok(action.includes(`title="@L["${label} {0}", row.Code]"`));
    assert.ok(action.includes(`aria-label="@L["${label} {0}", row.Code]"`));
    assert.ok(action.includes(`asp-route-mode="${label.toLowerCase()}"`));
    assert.match(action,/asp-route-id="@row.Id"/);
    assert.match(action,/<svg[^>]*aria-hidden="true"/);
    assert.ok(action.includes(`<span class="sr-only">@L["${label}"]</span>`));
  }
});
test('edit eligibility and vacancy column alignment remain unchanged',()=>{
  assert.match(view,/row.ArchivedAt==null&&Model.Access.CanEdit&&!row.Locked/);
  assert.match(view,/recruitment-edit-action recruitment-table-action/);
  const css=fs.readFileSync(path.join(root,'wwwroot/css/recruitment-workflow.css'),'utf8');
  assert.match(css,/\.recruitment-table-action:focus-visible/);
  assert.match(css,/\.recruitment-table-action \{ flex-basis: 44px/);
});
