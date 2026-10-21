const { test } = require('node:test');
const assert = require('node:assert/strict');

// Offer Approval Setup 2-step dropdown synchronization and step limit logic
function filterUsersByRoleCode(users, roleCode) {
    if (!roleCode || !String(roleCode).trim()) return [];
    var code = String(roleCode).trim().toUpperCase();
    return users.filter(function (u) {
        var rcodes = u.RoleCodes || u.roleCodes || [];
        return rcodes.some(function (r) { return String(r).toUpperCase() === code; });
    });
}

function resolveApproverOptions(users, roleCode, currentSelectedId) {
    var filtered = filterUsersByRoleCode(users, roleCode);
    var options = [];
    options.push({
        value: '',
        text: roleCode
            ? (filtered.length > 0 ? 'Any member in user group' : 'No users in this user group')
            : 'Select a user group first',
        selected: false
    });

    var found = false;
    filtered.forEach(function (u) {
        var idStr = String(u.Id !== undefined ? u.Id : u.id);
        var labelStr = u.Label !== undefined ? u.Label : u.label;
        var isSelected = idStr === String(currentSelectedId);
        if (isSelected) found = true;
        options.push({
            value: idStr,
            text: labelStr,
            selected: isSelected
        });
    });

    var finalValue = found ? String(currentSelectedId) : '';
    if (!found) {
        options[0].selected = true;
    }
    return { options: options, selectedValue: finalValue };
}

function capStepsToTwo(steps) {
    if (!steps || !Array.isArray(steps)) return [];
    return steps.slice(0, 2);
}

function matchWorkflowRule(rules, targetDeptId) {
    if (!rules || !Array.isArray(rules)) return null;
    return rules.find(function (r) {
        var rDept = r.departmentId !== undefined ? r.departmentId : r.DepartmentId;
        return (targetDeptId === null && (rDept === null || rDept === undefined))
            || (targetDeptId !== null && Number(rDept) === Number(targetDeptId));
    }) || null;
}

function resolveEffectiveWorkflow(activeWorkflows, candidateDeptId) {
    if (!activeWorkflows || !Array.isArray(activeWorkflows)) return null;
    if (candidateDeptId !== null && candidateDeptId !== undefined) {
        var deptWf = activeWorkflows.find(function (w) {
            var dId = w.departmentId !== undefined ? w.departmentId : w.DepartmentId;
            return dId !== null && dId !== undefined && Number(dId) === Number(candidateDeptId);
        });
        if (deptWf) return deptWf;
    }
    return activeWorkflows.find(function (w) {
        var dId = w.departmentId !== undefined ? w.departmentId : w.DepartmentId;
        return dId === null || dId === undefined;
    }) || null;
}

// Tests
const mockUsers = [
    { Id: 101, Label: 'Alice HR (alice@hrms.com)', RoleCodes: ['HR_MANAGER'] },
    { Id: 102, Label: 'Bob Super (bob@hrms.com)', RoleCodes: ['SUPER_ADMIN'] },
    { Id: 103, Label: 'Charlie General (charlie@hrms.com)', RoleCodes: ['EMPLOYEE'] },
    { Id: 104, Label: 'Diana Multi (diana@hrms.com)', RoleCodes: ['HR_MANAGER', 'SUPER_ADMIN'] }
];

test('offer approval: filterUsersByRoleCode returns only users belonging to the specified role code', () => {
    const hrUsers = filterUsersByRoleCode(mockUsers, 'HR_MANAGER');
    assert.equal(hrUsers.length, 2);
    assert.deepEqual(hrUsers.map(u => u.Id), [101, 104]);

    const saUsers = filterUsersByRoleCode(mockUsers, 'SUPER_ADMIN');
    assert.equal(saUsers.length, 2);
    assert.deepEqual(saUsers.map(u => u.Id), [102, 104]);

    const emptyUsers = filterUsersByRoleCode(mockUsers, 'NON_EXISTENT_ROLE');
    assert.equal(emptyUsers.length, 0);

    const nullRoleUsers = filterUsersByRoleCode(mockUsers, null);
    assert.equal(nullRoleUsers.length, 0);
});

test('offer approval: resolveApproverOptions preserves selected approver if in role', () => {
    const res = resolveApproverOptions(mockUsers, 'HR_MANAGER', 104);
    assert.equal(res.selectedValue, '104');
    const selectedOption = res.options.find(o => o.selected);
    assert.equal(selectedOption.value, '104');
    assert.equal(selectedOption.text, 'Diana Multi (diana@hrms.com)');
});

test('offer approval: resolveApproverOptions resets to default if selected user not in new role', () => {
    const res = resolveApproverOptions(mockUsers, 'SUPER_ADMIN', 101); // 101 is only HR_MANAGER
    assert.equal(res.selectedValue, '');
    assert.equal(res.options[0].selected, true);
    assert.equal(res.options[0].text, 'Any member in user group');
});

test('offer approval: capStepsToTwo limits steps to at most 2 steps', () => {
    const fiveSteps = [
        { StepOrder: 1, StepName: 'Step 1' },
        { StepOrder: 2, StepName: 'Step 2' },
        { StepOrder: 3, StepName: 'Step 3' },
        { StepOrder: 4, StepName: 'Step 4' },
        { StepOrder: 5, StepName: 'Step 5' }
    ];
    const capped = capStepsToTwo(fiveSteps);
    assert.equal(capped.length, 2);
    assert.equal(capped[0].StepName, 'Step 1');
    assert.equal(capped[1].StepName, 'Step 2');
});

test('offer approval: matchWorkflowRule finds company default or department rule correctly', () => {
    const rules = [
        { id: 1, departmentId: null, workflowName: 'Company Default Offer Approval' },
        { id: 2, departmentId: 10, workflowName: 'IT Dept Offer Approval' },
        { id: 3, departmentId: 20, workflowName: 'Sales Dept Offer Approval' }
    ];

    const defRule = matchWorkflowRule(rules, null);
    assert.equal(defRule.id, 1);
    assert.equal(defRule.workflowName, 'Company Default Offer Approval');

    const itRule = matchWorkflowRule(rules, 10);
    assert.equal(itRule.id, 2);
    assert.equal(itRule.workflowName, 'IT Dept Offer Approval');

    const unconfigured = matchWorkflowRule(rules, 999);
    assert.equal(unconfigured, null);
});

test('offer approval: resolveEffectiveWorkflow prioritizes department override over company default', () => {
    const activeWorkflows = [
        { id: 101, departmentId: null, workflowName: 'Company Default Offer Flow', versionNo: 2 },
        { id: 202, departmentId: 10, workflowName: 'Engineering Offer Flow', versionNo: 1 }
    ];

    // Case 1: Candidate position is in Engineering (dept 10) -> Must resolve Engineering Offer Flow
    const resolvedEng = resolveEffectiveWorkflow(activeWorkflows, 10);
    assert.equal(resolvedEng.id, 202);
    assert.equal(resolvedEng.workflowName, 'Engineering Offer Flow');

    // Case 2: Candidate position is in HR (dept 30, no specific dept workflow) -> Falls back to Company Default
    const resolvedHr = resolveEffectiveWorkflow(activeWorkflows, 30);
    assert.equal(resolvedHr.id, 101);
    assert.equal(resolvedHr.workflowName, 'Company Default Offer Flow');

    // Case 3: Candidate has no department (null) -> Resolves Company Default
    const resolvedNullDept = resolveEffectiveWorkflow(activeWorkflows, null);
    assert.equal(resolvedNullDept.id, 101);
    assert.equal(resolvedNullDept.workflowName, 'Company Default Offer Flow');

    // Case 4: No workflows configured -> Returns null
    const resolvedEmpty = resolveEffectiveWorkflow([], 10);
    assert.equal(resolvedEmpty, null);
});
