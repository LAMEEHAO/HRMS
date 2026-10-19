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
    assert.match(action,/aria-label="[^"\n]+@row.Name"/);
    assert.match(action,/<svg[^>]*aria-hidden="true"/);
    assert.match(action,/<span class="sr-only">/);
  }
  assert.match(view,/row.StatusCode == "CANCELLED" && Model.Access.CanCreate/);
  assert.match(view,/asp-page-handler="CancelInterview"/);
  assert.match(view,/name="cancelReason"[^>]*required minlength="5"/);
});

test('workflow disclosure retains native keyboard behaviour, permissions and versioned save binding',()=>{
  const start=view.indexOf('@if(Model.Section == "job-offers" && Model.Access.CanApprove)');
  const panel=view.slice(start,view.indexOf('@if(!Model.IsRecordOpen)',start));
  assert.ok(start>=0);
  assert.match(panel,/<details open="@\(!ViewData.ModelState.IsValid/);
  assert.match(panel,/<summary class="offer-workflow-summary">/);
  assert.match(panel,/asp-page-handler="SaveOfferWorkflow"/);
  assert.match(panel,/asp-for="OfferWorkflowInput.Id"/);
  assert.match(panel,/OfferWorkflowInput.Steps\[@idx\].ApproverUserId/);
});
