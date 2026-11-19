const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const root=path.resolve(__dirname,'../..');
const read=p=>fs.readFileSync(path.join(root,p),'utf8');
const view=read('Pages/Dashboard/Recruitment.cshtml');

test('candidate consent and internal review are separate and preserve all field bindings',()=>{
  const consent=view.indexOf('<h3>@L["Privacy consent"]</h3>'),review=view.indexOf('<h3>@L["Internal record review"]</h3>');
  assert.ok(consent>=0 && review>consent);
  for(const name of ['PrivacyNoticeVersion','DataConsent','AcknowledgeRecruitmentDuplicate','Reopen','Reason'])assert.match(view,new RegExp(`asp-for="Input\\.${name}"`));
  assert.match(view,/<fieldset disabled="@\(!Model.Editable\)"/);
  assert.match(view,/approval permission required/);
});
test('background sections explain missing records and retain indexed editors',()=>{
  for(const [list,message] of [['Education','No education details provided.'],['Employment','No employment history provided.'],['References','No references provided.']]){
    assert.ok(view.includes(message));
    assert.ok(view.includes(`n<Model.Input.${list}.Count`));
    assert.ok(view.includes(`asp-for="Input.${list}[n].Id"`));
  }
});
test('document buttons keep protected routes and use visible labels and safe file-name rendering',()=>{
  const doc=read('Pages/Shared/_RecruitmentDocumentCard.cshtml');
  assert.equal((doc.match(/asp-page="\/Dashboard\/RecruitmentDocument"/g)||[]).length,2);
  assert.match(doc,/@if\(Model.Exists\)/);
  assert.match(doc,/asp-route-inline="true"/);
  assert.match(doc,/data-smooth-navigation="off"/);
  assert.match(doc,/rel="noopener noreferrer"/);
  assert.match(doc,/<\/svg>@L\["View"\]<\/a>/);assert.match(doc,/<\/svg>@L\["Download"\]<\/a>/);
  assert.match(doc,/@Model.FileName/);assert.doesNotMatch(doc,/Html\.Raw/);
});
test('the completed screening shortcut follows existing allowed-section navigation',()=>{
  assert.match(view,/@if\(Model.AllowedSections.ContainsKey\(nextSection\)\)/);
  assert.match(view,/asp-route-section="@nextSection"/);
  assert.match(view,/class="candidate-stage-card span-two"/);
});
