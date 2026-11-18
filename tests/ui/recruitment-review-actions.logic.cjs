const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const root=path.resolve(__dirname,'../..');
const view=fs.readFileSync(path.join(root,'Pages/Dashboard/Recruitment.cshtml'),'utf8');

test('compact interview actions retain their protected destinations and accessible labels',()=>{
  for(const tab of ['dossier','scorecard']){
    const action=[...view.matchAll(/<a class="[^"]*recruitment-icon-action"[^>]*>[\s\S]*?<\/a>/g)]
      .map(m=>m[0]).find(a=>a.includes(`asp-route-Tab="${tab}"`));
    assert.ok(action,tab);
    assert.match(action,/asp-page="\/Dashboard\/Interviews"/);
    assert.match(action,/asp-route-Id="@row.Id"/);
    assert.match(action,/aria-label="@L\["[^"\n]+", row.Name\]"/);
    assert.match(action,/<svg[^>]*aria-hidden="true"/);
    assert.match(action,/<span class="sr-only">/);
  }
  assert.match(view,/row.StatusCode == "CANCELLED" && Model.Access.CanCreate/);
  assert.match(view,/asp-page-handler="CancelInterview"/);
  assert.match(view,/name="cancelReason"[^>]*required minlength="5"/);
});

test('workflow configuration is separated from prepare job offer view and managed in dedicated setup',()=>{
  assert.doesNotMatch(view, /offer-workflow-settings/);
  assert.doesNotMatch(view, /asp-page-handler="SaveOfferWorkflow"/);
  assert.doesNotMatch(view, /Hiring \/ Reporting Manager/);
  const setupView = fs.readFileSync(path.join(root, 'Pages/Dashboard/OfferApprovalSetup.cshtml'), 'utf8');
  assert.match(setupView, /asp-page-handler="Save"/);
  assert.match(setupView, /data-approval-form/);
});
