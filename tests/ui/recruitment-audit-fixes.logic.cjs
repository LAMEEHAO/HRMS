const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const root=path.resolve(__dirname,'../..');
const read=p=>fs.readFileSync(path.join(root,p),'utf8');

// Static guardrails complement the SQL-backed page tests and real Razor HTTP tests.
test('every recruitment stage renders the shared bounded pager rather than silently stopping at 100',()=>{
  for(const stage of ['Requisitions','Vacancies','Candidates','Offers','Interviews']){
    assert.match(read(`Pages/Dashboard/Recruitment${stage}.cshtml`),/_RecruitmentPager/);
    const model=read(`Pages/Dashboard/Recruitment${stage}.cshtml.cs`);
    assert.doesNotMatch(model,/Take\(100\)/);
    assert.match(model,/Math\.Clamp\(PageNumber,1,TotalPages\)/);
  }
  const pager=read('Pages/Shared/_RecruitmentPager.cshtml');
  assert.match(pager,/Request\.Query\.ToDictionary/);
  assert.match(pager,/QueryHelpers\.AddQueryString/);
  assert.match(pager,/aria-label="@L\["Recruitment pages"\]"/);
});
test('pipeline action links target record pages and interview tabs instead of ignored list IDs',()=>{
  const pipeline=read('Services/RecruitmentPipelineService.cs');
  assert.doesNotMatch(pipeline,/\/Dashboard\/RecruitmentWorkflow\?roleDashboard/);
  assert.match(pipeline,/recruitment-workflow\/requisitions\?id=/);
  assert.match(pipeline,/recruitment\/job-offers\?mode=view&id=/);
  assert.match(pipeline,/interviews\?Tab=scorecard&Id=/);
});
test('careers does not advertise an absent default privacy notice',()=>{
  const layout=read('Pages/Careers/_CareersLayout.cshtml');
  assert.doesNotMatch(layout,/\/Recruitment\/PrivacyNotice/);
  assert.match(layout,/if \(!string\.IsNullOrWhiteSpace\(privacyUrl\)\)/);
});
test('production recruitment pages cannot be put into legacy-list mode by a test request header',()=>{
  for(const page of ['Recruitment','RecruitmentWorkflow']){
    const model=read(`Pages/Dashboard/${page}.cshtml.cs`);
    assert.doesNotMatch(model,/X-Interview-Test-User/);
    assert.match(model,/RecruitmentLegacyView\.Enabled\(HttpContext\)/);
  }
});
