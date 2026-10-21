const fs = require('fs');

let raw = fs.readFileSync('Services/RecruitmentService.OfferWorkflow.cs', 'utf8');
const isCrlf = raw.includes('\r\n');
let code = raw.replace(/\r\n/g, '\n');

// 1. Department validation
const target1 = `            if (input.EffectiveFrom.HasValue && input.EffectiveTo.HasValue && input.EffectiveTo < input.EffectiveFrom)
                throw new EmployeeRuleException("Workflow effective end date must be on or after the effective start date.");`;
const repl1 = `            if (input.EffectiveFrom.HasValue && input.EffectiveTo.HasValue && input.EffectiveTo < input.EffectiveFrom)
                throw new EmployeeRuleException("Workflow effective end date must be on or after the effective start date.");
            if (input.DepartmentId.HasValue && !await db.Departments.AnyAsync(d => d.Id == input.DepartmentId.Value && d.CompanyId == Company && d.IsActive && d.DeletedAt == null, ct))
                throw new EmployeeRuleException("The selected department is unavailable in this company.");`;

if (!code.includes(target1)) {
    console.error('Target 1 not found');
    process.exit(1);
}
code = code.replace(target1, repl1);

// 2. otherActive scoping by department
const target2 = `var otherActive = await db.Set<ApprovalWorkflowDefinition>()
                    .Where(w => w.CompanyId == Company && w.ProcessCode == JobOfferProcessCode && w.IsActive && w.DeletedAt == null && w.Id != (existing != null ? existing.Id : 0))
                    .ToListAsync(ct);`;
const repl2 = `var otherActive = await db.Set<ApprovalWorkflowDefinition>()
                    .Where(w => w.CompanyId == Company && w.ProcessCode == JobOfferProcessCode && w.DepartmentId == input.DepartmentId && w.IsActive && w.DeletedAt == null && w.Id != (existing != null ? existing.Id : 0))
                    .ToListAsync(ct);`;

if (!code.includes(target2)) {
    console.error('Target 2 not found');
    process.exit(1);
}
code = code.replace(target2, repl2);

// 3. nextVersion and target creation
const target3 = `                target = new ApprovalWorkflowDefinition
                {
                    CompanyId = Company,
                    ProcessCode = JobOfferProcessCode,
                    WorkflowName = input.WorkflowName.Trim(),
                    VersionNo = nextVersion,
                    IsActive = input.IsActive,
                    EffectiveFrom = input.EffectiveFrom,
                    EffectiveTo = input.EffectiveTo
                };`;
const repl3 = `                target = new ApprovalWorkflowDefinition
                {
                    CompanyId = Company,
                    DepartmentId = input.DepartmentId,
                    ProcessCode = JobOfferProcessCode,
                    WorkflowName = input.WorkflowName.Trim(),
                    VersionNo = nextVersion,
                    IsActive = input.IsActive,
                    EffectiveFrom = input.EffectiveFrom,
                    EffectiveTo = input.EffectiveTo
                };`;

if (!code.includes(target3)) {
    console.error('Target 3 not found');
    process.exit(1);
}
code = code.replace(target3, repl3);

// 4. Update existing target
const target4 = `                target = existing;
                target.WorkflowName = input.WorkflowName.Trim();`;
const repl4 = `                target = existing;
                target.DepartmentId = input.DepartmentId;
                target.WorkflowName = input.WorkflowName.Trim();`;

if (!code.includes(target4)) {
    console.error('Target 4 not found');
    process.exit(1);
}
code = code.replace(target4, repl4);

// 5. InitiateOfferApprovalWorkflowAsync department resolution
const target5 = `        var workflow = await db.Set<ApprovalWorkflowDefinition>().AsNoTracking()
            .Where(w => w.CompanyId == Company && w.ProcessCode == JobOfferProcessCode && w.IsActive && w.DeletedAt == null
                && (w.EffectiveFrom == null || w.EffectiveFrom <= today)
                && (w.EffectiveTo == null || w.EffectiveTo >= today))
            .OrderByDescending(w => w.VersionNo)
            .ThenByDescending(w => w.Id)
            .FirstOrDefaultAsync(ct);`;

const repl5 = `        long? deptId = null;
        if (app.AppliedPositionId > 0)
        {
            deptId = await db.Positions.Where(p => p.Id == app.AppliedPositionId).Select(p => p.DepartmentId).FirstOrDefaultAsync(ct);
        }
        if (!deptId.HasValue && app.VacancyId > 0)
        {
            deptId = await (from v in db.Set<JobVacancy>()
                            join pos in db.Positions on v.PositionId equals pos.Id
                            where v.Id == app.VacancyId
                            select pos.DepartmentId).FirstOrDefaultAsync(ct);
        }

        var activeWorkflows = await db.Set<ApprovalWorkflowDefinition>().AsNoTracking()
            .Where(w => w.CompanyId == Company && w.ProcessCode == JobOfferProcessCode && w.IsActive && w.DeletedAt == null
                && (w.EffectiveFrom == null || w.EffectiveFrom <= today)
                && (w.EffectiveTo == null || w.EffectiveTo >= today))
            .OrderByDescending(w => w.VersionNo)
            .ThenByDescending(w => w.Id)
            .ToListAsync(ct);

        var workflow = (deptId.HasValue ? activeWorkflows.FirstOrDefault(w => w.DepartmentId == deptId.Value) : null)
            ?? activeWorkflows.FirstOrDefault(w => w.DepartmentId == null);`;

if (!code.includes(target5)) {
    console.error('Target 5 not found');
    process.exit(1);
}
code = code.replace(target5, repl5);

if (isCrlf) {
    code = code.replace(/\n/g, '\r\n');
}

fs.writeFileSync('Services/RecruitmentService.OfferWorkflow.cs', code, 'utf8');
console.log('OfferWorkflow.cs updated successfully.');
