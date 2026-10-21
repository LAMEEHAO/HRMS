const { test } = require('node:test');
const assert = require('node:assert/strict');

// Interview Approval Setup 1-step dropdown synchronization logic
function filterUsersByRole(users, roleId) {
    if (!roleId || roleId <= 0) return [];
    return users.filter(function (u) {
        var rids = u.RoleIds || u.roleIds || [];
        return rids.some(function (r) { return Number(r) === Number(roleId); });
    });
}

function resolveApproverOptions(users, roleId, currentSelectedId) {
    var filtered = filterUsersByRole(users, roleId);
    var options = [];
    options.push({
        value: '',
        text: roleId > 0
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

function resolveAlternateOptions(users, roleId, currentSelectedId) {
    var filtered = filterUsersByRole(users, roleId);
    var options = [];
    options.push({
        value: '',
        text: 'No alternate',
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

test('interview approval: filterUsersByRole returns only users belonging to the specified role', () => {
    const mockUsers = [
        { id: 101, label: 'Alice (HR)', roleIds: [2, 5] },
        { id: 102, label: 'Bob (Hiring Mgr)', roleIds: [3] },
        { id: 103, label: 'Charlie (HR)', roleIds: [2] },
        { id: 104, label: 'Diana (Admin)', roleIds: [1] }
    ];

    const hrUsers = filterUsersByRole(mockUsers, 2);
    assert.equal(hrUsers.length, 2);
    assert.deepEqual(hrUsers.map(u => u.id), [101, 103]);

    const adminUsers = filterUsersByRole(mockUsers, 1);
    assert.equal(adminUsers.length, 1);
    assert.equal(adminUsers[0].id, 104);

    const empty = filterUsersByRole(mockUsers, 999);
    assert.equal(empty.length, 0);
});

test('interview approval: resolveApproverOptions preserves selected approver if in role', () => {
    const mockUsers = [
        { id: 101, label: 'Alice (HR)', roleIds: [2] },
        { id: 103, label: 'Charlie (HR)', roleIds: [2] }
    ];

    const result = resolveApproverOptions(mockUsers, 2, '103');
    assert.equal(result.selectedValue, '103');
    assert.equal(result.options.length, 3);
    assert.equal(result.options[2].selected, true);
});

test('interview approval: resolveApproverOptions resets to default if selected user not in new role', () => {
    const mockUsers = [
        { id: 101, label: 'Alice (HR)', roleIds: [2] },
        { id: 102, label: 'Bob (Hiring Mgr)', roleIds: [3] }
    ];

    // Was previously 102 (Bob), but user group changed to 2 (HR)
    const result = resolveApproverOptions(mockUsers, 2, '102');
    assert.equal(result.selectedValue, '');
    assert.equal(result.options[0].selected, true);
    assert.equal(result.options[0].text, 'Any member in user group');
});

test('interview approval: resolveAlternateOptions handles empty or alternate user gracefully', () => {
    const mockUsers = [
        { id: 101, label: 'Alice (HR)', roleIds: [2] }
    ];

    const result = resolveAlternateOptions(mockUsers, 2, '');
    assert.equal(result.selectedValue, '');
    assert.equal(result.options[0].text, 'No alternate');
    assert.equal(result.options[0].selected, true);
});
