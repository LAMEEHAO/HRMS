const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');const path=require('node:path');
const read=p=>fs.readFileSync(path.join(__dirname,'../..',p),'utf8');
test('master readiness is read-only and removed repair statements stay in manual deployment scripts',()=>{
 for(const page of ['Company','BranchSite','Department','Position','JobGrade','ReferenceData']){
  const source=read(`Services/${page}SchemaService.cs`);assert.match(source,/HrMasterSchemaReadiness.CheckAsync/);assert.doesNotMatch(source,/ExecuteSql|ALTER TABLE|UPDATE dbo|CREATE INDEX|ALTER SEQUENCE/);
 }
 assert.match(read('Database/CompanySupport.sql'),/ApproveHrMasterDataDeployment/);
});
test('all HR master save and toggle routes retain strict concurrency, permissions and a shared audit writer',()=>{
 for(const name of ['Company','BranchSite','Department','Position','JobGrade','HrReferenceData']){
  const source=read(`Pages/Dashboard/${name}.cshtml.cs`);assert.match(source,/HrMasterConcurrency.Apply\(db.Entry\(\w+\), Input.RowVersion\)/);assert.match(source,/HrMasterConcurrency.Apply\(db.Entry\(\w+\), rowVersion\)/);assert.match(source,/setupWriter.SaveAsync/);assert.match(source,/if\s*\(!CanEdit\)\s*return Forbid\(\)/);
 }
});
test('archived login is distinguishable and cannot display replacement-account controls in its card',()=>{
 const source=read('Pages/Dashboard/EmployeeList.cshtml');assert.match(source,/value="archived"/);assert.match(source,/else if \(employee.LoginAccountArchived\)/);assert.match(source,/Archived login — review recovery/);
 assert.match(read('Services/ExistingEmployeeLoginService.cs'),/Where\(u => u.EmployeeId == employeeId\)/);
});
test('clearance register uses the shared status, supports review filtering and still uses accessible table controls',()=>{
 const view=read('Pages/Dashboard/AssetExitClearance.cshtml');assert.match(view,/var state=row.Status/);assert.match(view,/value="REVIEW_REQUIRED"/);assert.match(view,/aria-label="@L\["Clearance pages"\]"/);
 const page=read('Pages/Dashboard/AssetExitClearance.cshtml.cs');assert.match(page,/Status=="REVIEW_REQUIRED"/);assert.match(page,/x.ReviewRequired/);
});
