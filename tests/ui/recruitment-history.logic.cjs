const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const root=path.resolve(__dirname,'../..');
const read=p=>fs.readFileSync(path.join(root,p),'utf8');

test('recruitment, requisition and interview histories share the timeline without sorting audit records',()=>{
  for(const page of ['Recruitment','RecruitmentWorkflow','Interviews']){
    const view=read(`Pages/Dashboard/${page}.cshtml`);
    assert.match(view,/recruitment-history\.css/);
    assert.match(view,/_RecruitmentHistoryTimeline/);
    assert.doesNotMatch(view,/Model\.(?:History|HrEvents|Approvals|Decisions|Events)\.OrderBy/);
  }
});
test('history uses encoded Razor output, semantic dates and a conditional transition arrow',()=>{
  const view=read('Pages/Shared/_RecruitmentHistoryTimeline.cshtml');
  assert.doesNotMatch(view,/Html\.Raw|innerHTML/);
  assert.match(view,/<ol class="recruitment-history-timeline" role="list">/);
  assert.match(view,/<time datetime=/);
  assert.match(view,/@entry\.Note/);
  assert.match(view,/if\(!string\.IsNullOrWhiteSpace\(entry.FromStatus\)\)/);
  assert.match(view,/No history recorded yet/);
});
test('interview review history keeps its existing access gate and starts collapsed',()=>{
  const view=read('Pages/Dashboard/Interviews.cshtml');
  assert.match(view,/@if\(Model.CanReview\)\{<details class="recruitment-history-disclosure"><summary>@L\["Decision and correction history"\]/);
  assert.doesNotMatch(view,/<details class="recruitment-history-disclosure" open/);
});
