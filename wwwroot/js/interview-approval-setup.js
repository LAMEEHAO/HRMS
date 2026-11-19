(function () {
    'use strict';

    function findElem(name, id) {
        return document.querySelector('select[name="' + name + '"]')
            || (id ? document.getElementById(id) : null)
            || document.getElementById(name);
    }

    function getUsers() {
        var textarea = document.getElementById('all-users-json-data');
        if (textarea && textarea.value) {
            try { return JSON.parse(textarea.value); } catch (e) { }
        }
        var dataDiv = document.getElementById('all-users-data');
        if (dataDiv && dataDiv.dataset.users) {
            try { return JSON.parse(dataDiv.dataset.users); } catch (e) { }
        }
        var form = document.querySelector('[data-approval-users]');
        if (form && form.dataset.approvalUsers) {
            try { return JSON.parse(form.dataset.approvalUsers); } catch (e) { }
        }
        var usersScript = document.getElementById('all-users-json');
        if (usersScript && usersScript.textContent) {
            try { return JSON.parse(usersScript.textContent); } catch (e) { }
        }
        return [];
    }

    function getRules() {
        var textarea = document.getElementById('all-rules-json-data');
        if (textarea && textarea.value) {
            try { return JSON.parse(textarea.value); } catch (e) { }
        }
        return [];
    }

    function syncDropdown(roleSelect, reviewerSelect, alternateSelect) {
        if (!roleSelect) return;
        var users = getUsers();
        var roleId = parseInt(roleSelect.value, 10) || 0;

        var filteredUsers = roleId > 0
            ? users.filter(function (u) {
                var rids = u.RoleIds || u.roleIds || [];
                return rids.some(function (r) { return Number(r) === roleId; });
            })
            : [];

        function updateSelect(sel, isAlt) {
            if (!sel) return;
            var currentVal = sel.value;
            if (!currentVal && sel.dataset.selectedVal) {
                currentVal = sel.dataset.selectedVal;
            }

            sel.innerHTML = '';

            var defOpt = document.createElement('option');
            defOpt.value = '';
            if (isAlt) {
                defOpt.textContent = t('No alternate');
            } else {
                defOpt.textContent = roleId > 0
                    ? (filteredUsers.length > 0 ? t('Any member in user group') : t('No users in this user group'))
                    : t('Select a user group first');
            }
            sel.appendChild(defOpt);

            var found = false;
            filteredUsers.forEach(function (u) {
                var opt = document.createElement('option');
                var idStr = String(u.Id !== undefined ? u.Id : u.id);
                var labelStr = u.Label !== undefined ? u.Label : u.label;
                opt.value = idStr;
                opt.textContent = labelStr;
                if (idStr === String(currentVal)) {
                    opt.selected = true;
                    found = true;
                }
                sel.appendChild(opt);
            });

            if (!found) {
                sel.value = '';
            } else {
                sel.value = currentVal;
            }
            sel.dataset.selectedVal = sel.value;
        }

        updateSelect(reviewerSelect, false);
        updateSelect(alternateSelect, true);
    }

    function init() {
        var roleSelect = findElem('RoleId', 'interview-role-select');
        var approverSelect = findElem('ApproverUserId', 'interview-approver-select');
        var alternateSelect = findElem('AlternateUserId', 'interview-alternate-select');
        var deptSelect = findElem('DepartmentId');
        var idInput = document.getElementById('interview-rule-id') || document.querySelector('input[name="Id"]');
        var versionInput = document.getElementById('interview-rule-version') || document.querySelector('input[name="RowVersion"]');
        var activeCheckbox = document.querySelector('input[name="IsActive"]');
        var headingElem = document.querySelector('.company-card-header h2');

        if (approverSelect && approverSelect.value) {
            approverSelect.dataset.selectedVal = approverSelect.value;
        }
        if (alternateSelect && alternateSelect.value) {
            alternateSelect.dataset.selectedVal = alternateSelect.value;
        }

        if (deptSelect) {
            deptSelect.addEventListener('change', function () {
                var rules = getRules();
                var deptVal = deptSelect.value;
                var targetDeptId = deptVal === '' ? null : parseInt(deptVal, 10);

                var matched = rules.find(function (r) {
                    var rDept = r.departmentId !== undefined ? r.departmentId : r.DepartmentId;
                    return (targetDeptId === null && (rDept === null || rDept === undefined))
                        || (targetDeptId !== null && Number(rDept) === targetDeptId);
                });

                if (matched) {
                    if (idInput) idInput.value = matched.id || matched.Id || '';
                    if (versionInput) versionInput.value = matched.rowVersion || matched.RowVersion || '';
                    if (roleSelect) roleSelect.value = matched.roleId || matched.RoleId || '';
                    if (approverSelect) approverSelect.dataset.selectedVal = String(matched.approverUserId || matched.ApproverUserId || '');
                    if (alternateSelect) alternateSelect.dataset.selectedVal = String(matched.alternateUserId || matched.AlternateUserId || '');
                    if (activeCheckbox) activeCheckbox.checked = matched.isActive !== false;
                    if (headingElem) headingElem.textContent = t('Edit interview approval route');
                } else {
                    if (idInput) idInput.value = '';
                    if (versionInput) versionInput.value = '';
                    if (approverSelect) approverSelect.dataset.selectedVal = '';
                    if (alternateSelect) alternateSelect.dataset.selectedVal = '';
                    if (activeCheckbox) activeCheckbox.checked = true;
                    if (headingElem) headingElem.textContent = t('Add interview approval route');
                }
                syncDropdown(roleSelect, approverSelect, alternateSelect);
            });
        }

        if (roleSelect) {
            roleSelect.addEventListener('change', function () {
                if (approverSelect) approverSelect.dataset.selectedVal = '';
                if (alternateSelect) alternateSelect.dataset.selectedVal = '';
                syncDropdown(roleSelect, approverSelect, alternateSelect);
            });
            syncDropdown(roleSelect, approverSelect, alternateSelect);
        }
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }
})();
