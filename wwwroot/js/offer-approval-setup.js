(function () {
    'use strict';

    function findElem(id) {
        return document.getElementById(id);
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

    function syncDropdown(roleSelect, approverSelect) {
        if (!roleSelect || !approverSelect) return;
        var users = getUsers();
        var roleCode = (roleSelect.value || '').trim();

        var filteredUsers = roleCode
            ? users.filter(function (u) {
                var rcodes = u.RoleCodes || u.roleCodes || [];
                return rcodes.some(function (r) { return String(r).toUpperCase() === roleCode.toUpperCase(); });
            })
            : [];

        var currentVal = approverSelect.value;
        if (!currentVal && approverSelect.dataset.selectedVal) {
            currentVal = approverSelect.dataset.selectedVal;
        }

        approverSelect.innerHTML = '';

        var defOpt = document.createElement('option');
        defOpt.value = '';
        defOpt.textContent = roleCode
            ? (filteredUsers.length > 0 ? t('Any member in user group') : t('No users in this user group'))
            : t('Select a user group first');
        approverSelect.appendChild(defOpt);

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
            approverSelect.appendChild(opt);
        });

        if (!found) {
            approverSelect.value = '';
        } else {
            approverSelect.value = currentVal;
        }
        approverSelect.dataset.selectedVal = approverSelect.value;
    }

    function syncStep1() {
        var role = findElem('step1-role-select');
        var approver = findElem('step1-approver-select');
        syncDropdown(role, approver);
    }

    function syncStep2() {
        var role = findElem('step2-role-select');
        var approver = findElem('step2-approver-select');
        syncDropdown(role, approver);
    }

    function init() {
        var role1 = findElem('step1-role-select');
        var role2 = findElem('step2-role-select');
        var approver1 = findElem('step1-approver-select');
        var approver2 = findElem('step2-approver-select');
        var deptSelect = findElem('offer-department-select');

        var idInput = findElem('offer-workflow-id');
        var nameInput = findElem('offer-workflow-name');
        var fromInput = findElem('offer-effective-from');
        var toInput = findElem('offer-effective-to');
        var activeCheckbox = findElem('offer-is-active');
        var headingElem = findElem('offer-form-heading');

        var step1Name = findElem('step1-name-input');
        var step1Req = findElem('step1-required-checkbox');
        var step2Name = findElem('step2-name-input');
        var step2Req = findElem('step2-required-checkbox');

        if (approver1 && approver1.value) approver1.dataset.selectedVal = approver1.value;
        if (approver2 && approver2.value) approver2.dataset.selectedVal = approver2.value;

        if (role1 && !role1.__hasRoleSyncBound) {
            role1.__hasRoleSyncBound = true;
            role1.addEventListener('change', function () {
                if (approver1) approver1.dataset.selectedVal = '';
                syncStep1();
            });
        }

        if (role2 && !role2.__hasRoleSyncBound) {
            role2.__hasRoleSyncBound = true;
            role2.addEventListener('change', function () {
                if (approver2) approver2.dataset.selectedVal = '';
                syncStep2();
            });
        }

        if (deptSelect && !deptSelect.__hasDeptBound) {
            deptSelect.__hasDeptBound = true;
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
                    if (nameInput) nameInput.value = matched.workflowName || matched.WorkflowName || '';
                    if (fromInput) fromInput.value = matched.effectiveFrom || matched.EffectiveFrom || '';
                    if (toInput) toInput.value = matched.effectiveTo || matched.EffectiveTo || '';
                    if (activeCheckbox) activeCheckbox.checked = matched.isActive !== false;
                    if (headingElem) headingElem.textContent = t('Edit offer approval workflow');

                    var steps = matched.steps || matched.Steps || [];
                    var s1 = steps[0] || {};
                    var s2 = steps[1] || {};

                    if (step1Name) step1Name.value = s1.stepName || s1.StepName || 'HR / Department Approval';
                    if (role1) role1.value = s1.approverRoleCode || s1.ApproverRoleCode || 'HR_MANAGER';
                    if (approver1) approver1.dataset.selectedVal = String(s1.approverUserId || s1.ApproverUserId || '');
                    if (step1Req) step1Req.checked = s1.isRequired !== false && s1.IsRequired !== false;

                    if (step2Name) step2Name.value = s2.stepName || s2.StepName || 'Executive / Director Approval';
                    if (role2) role2.value = s2.approverRoleCode || s2.ApproverRoleCode || 'SUPER_ADMIN';
                    if (approver2) approver2.dataset.selectedVal = String(s2.approverUserId || s2.ApproverUserId || '');
                    if (step2Req) step2Req.checked = s2.isRequired === true || s2.IsRequired === true;
                } else {
                    if (idInput) idInput.value = '';
                    var dText = deptSelect.selectedIndex >= 0 ? deptSelect.options[deptSelect.selectedIndex].text : '';
                    if (nameInput) nameInput.value = targetDeptId !== null ? dText + ' Job Offer Approval' : 'Company Job Offer Approval';
                    if (fromInput) fromInput.value = '';
                    if (toInput) toInput.value = '';
                    if (activeCheckbox) activeCheckbox.checked = true;
                    if (headingElem) headingElem.textContent = t('Configure offer approval workflow');

                    if (step1Name) step1Name.value = 'HR / Department Approval';
                    if (role1) role1.value = 'HR_MANAGER';
                    if (approver1) approver1.dataset.selectedVal = '';
                    if (step1Req) step1Req.checked = true;

                    if (step2Name) step2Name.value = 'Executive / Director Approval';
                    if (role2) role2.value = 'SUPER_ADMIN';
                    if (approver2) approver2.dataset.selectedVal = '';
                    if (step2Req) step2Req.checked = false;
                }

                syncStep1();
                syncStep2();
            });
        }

        syncStep1();
        syncStep2();
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }
    document.addEventListener('hrms:page-ready', init);
    requestAnimationFrame(init);
})();
