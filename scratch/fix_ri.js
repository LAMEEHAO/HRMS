const fs = require('fs');

let ri = fs.readFileSync('Services/RecruitmentInput.cs', 'utf8');
// revert the wrong replacement in RecruitmentInput
ri = ri.replace("    public long? Id { get; set; }\r\n    public long? DepartmentId { get; set; }\r\n    public string? RowVersion { get; set; }", "    public long? Id { get; set; }\r\n    public string? RowVersion { get; set; }");
// add DepartmentId into OfferWorkflowConfigInput
const owTarget = 'public sealed class OfferWorkflowConfigInput\r\n{\r\n    public long? Id { get; set; };';
// let's do regex
ri = ri.replace(/(public sealed class OfferWorkflowConfigInput\s*\{\s*public long\? Id \{ get; set; \};?)/, '$1\r\n    public long? DepartmentId { get; set; };');
fs.writeFileSync('Services/RecruitmentInput.cs', ri, 'utf8');
console.log('Fixed RecruitmentInput.cs');
