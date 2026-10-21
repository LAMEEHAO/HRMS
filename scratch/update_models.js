const fs = require('fs');

// 1. Models/RecruitmentModels.cs
let rm = fs.readFileSync('Models/RecruitmentModels.cs', 'utf8');
const rmTarget = 'public string ProcessCode { get; set; } = "JOB_OFFER";';
const rmRepl = 'public string ProcessCode { get; set; } = "JOB_OFFER";\r\n    public long? DepartmentId { get; set; }';
rm = rm.replace(rmTarget, rmRepl);
fs.writeFileSync('Models/RecruitmentModels.cs', rm, 'utf8');

// 2. Services/RecruitmentInput.cs
let ri = fs.readFileSync('Services/RecruitmentInput.cs', 'utf8');
const riTarget = 'public long? Id { get; set; }';
const riRepl = 'public long? Id { get; set; }\r\n    public long? DepartmentId { get; set; }';
ri = ri.replace(riTarget, riRepl);
fs.writeFileSync('Services/RecruitmentInput.cs', ri, 'utf8');

console.log('Models updated');
