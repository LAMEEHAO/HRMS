const { test } = require('node:test');
const assert = require('node:assert/strict');

// Requisition Approval Setup dropdown synchronization logic
function filterUsersByRole(users, roleId) {
    if (!roleId || roleId <= 0) return [];
    return users.filter(function (u) {
        var rids = u.RoleIds || u.roleIds || [];
        return rids.indexOf(roleId) !== -1;
    });
}

function resolveReviewerOptions(users, roleId, currentSelectedId) {
    var filtered = filterUsersByRole(users, roleId);
    var options = [];
    options.push({
        value: '',
        text: roleId > 0 ? 'Any member in user group' : 'Select a user group first',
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

const mockUsers = [
    { Id: 101, Label: 'Alice (HR)', RoleIds: [1, 3] },
    { Id: 102, Label: 'Bob (HR)', RoleIds: [1] },
    { Id: 201, Label: 'Charlie (Management)', RoleIds: [2] },
    { Id: 202, Label: 'Diana (Management)', RoleIds: [2] },
    { Id: 301, Label: 'Evan (General)', RoleIds: [4] }
];

test('filterUsersByRole returns only users belonging to the specified role', () => {
    const hrUsers = filterUsersByRole(mockUsers, 1);
    assert.equal(hrUsers.length, 2);
    assert.deepEqual(hrUsers.map(u => u.Id), [101, 102]);

    const mgmtUsers = filterUsersByRole(mockUsers, 2);
    assert.equal(mgmtUsers.length, 2);
    assert.deepEqual(mgmtUsers.map(u => u.Id), [201, 202]);

    const empty = filterUsersByRole(mockUsers, 999);
    assert.equal(empty.length, 0);

    const zeroRole = filterUsersByRole(mockUsers, 0);
    assert.equal(zeroRole.length, 0);
});

test('resolveReviewerOptions preserves selected reviewer if they belong to the role', () => {
    const result = resolveReviewerOptions(mockUsers, 1, 102);
    assert.equal(result.selectedValue, '102');
    assert.equal(result.options.length, 3); // 1 default + 2 HR users
    const selectedOpt = result.options.find(o => o.selected);
    assert.equal(selectedOpt.value, '102');
});

test('resolveReviewerOptions resets to empty if selected user does not belong to the newly selected role', () => {
    // Current selected was 101 (HR), but user switches role to 2 (Management)
    const result = resolveReviewerOptions(mockUsers, 2, 101);
    assert.equal(result.selectedValue, '');
    assert.equal(result.options.length, 3); // 1 default + 2 Management users
    assert.equal(result.options[0].selected, true);
    assert.equal(result.options[0].text, 'Any member in user group');
});

test('resolveReviewerOptions handles role 0 or unselected gracefully', () => {
    const result = resolveReviewerOptions(mockUsers, 0, 101);
    assert.equal(result.selectedValue, '');
    assert.equal(result.options.length, 1);
    assert.equal(result.options[0].text, 'Select a user group first');
});

test('resolveAlternateOptions manages alternate reviewer dropdown correctly', () => {
    const result = resolveAlternateOptions(mockUsers, 2, 202);
    assert.equal(result.selectedValue, '202');
    assert.equal(result.options.length, 3);
    assert.equal(result.options[0].text, 'No alternate');

    // Switch to role 1 where Diana (202) is not a member
    const switched = resolveAlternateOptions(mockUsers, 1, 202);
    assert.equal(switched.selectedValue, '');
    assert.equal(switched.options[0].selected, true);
});
