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

    function syncStep1() {
        var step1Role = findElem('Step1RoleId', 'step1-role-select');
        var step1Reviewer = findElem('ReviewerId', 'step1-reviewer-select');
        var step1Alternate = findElem('AlternateId', 'step1-alternate-select');
        if (step1Role) {
            syncDropdown(step1Role, step1Reviewer, step1Alternate);
        }
    }

    function syncStep2() {
        var step2Role = findElem('Step2RoleId', 'step2-role-select');
        var step2Reviewer = findElem('Step2ReviewerId', 'step2-reviewer-select');
        var step2Alternate = findElem('Step2AlternateId', 'step2-alternate-select');
        if (step2Role) {
            syncDropdown(step2Role, step2Reviewer, step2Alternate);
        }
    }

    function init() {
        var step1Role = findElem('Step1RoleId', 'step1-role-select');
        var step2Role = findElem('Step2RoleId', 'step2-role-select');
        if (!step1Role && !step2Role) return;

        var step1Reviewer = findElem('ReviewerId', 'step1-reviewer-select');
        var step1Alternate = findElem('AlternateId', 'step1-alternate-select');
        var step2Reviewer = findElem('Step2ReviewerId', 'step2-reviewer-select');
        var step2Alternate = findElem('Step2AlternateId', 'step2-alternate-select');

        if (step1Reviewer && step1Reviewer.value) step1Reviewer.dataset.selectedVal = step1Reviewer.value;
        if (step1Alternate && step1Alternate.value) step1Alternate.dataset.selectedVal = step1Alternate.value;
        if (step2Reviewer && step2Reviewer.value) step2Reviewer.dataset.selectedVal = step2Reviewer.value;
        if (step2Alternate && step2Alternate.value) step2Alternate.dataset.selectedVal = step2Alternate.value;

        if (step1Role && !step1Role.__hasRoleSyncBound) {
            step1Role.__hasRoleSyncBound = true;
            step1Role.addEventListener('change', syncStep1);
            step1Role.addEventListener('input', syncStep1);
        }

        if (step2Role && !step2Role.__hasRoleSyncBound) {
            step2Role.__hasRoleSyncBound = true;
            step2Role.addEventListener('change', syncStep2);
            step2Role.addEventListener('input', syncStep2);
        }

        syncStep1();
        syncStep2();
    }

    if (!window.__requisitionApprovalSetupDelegated) {
        window.__requisitionApprovalSetupDelegated = true;
        document.addEventListener('change', function (e) {
            if (!e.target) return;
            if (e.target.matches && e.target.matches('#step1-role-select, [name="Step1RoleId"]')) {
                syncStep1();
            } else if (e.target.matches && e.target.matches('#step2-role-select, [name="Step2RoleId"]')) {
                syncStep2();
            }
        });
        document.addEventListener('input', function (e) {
            if (!e.target) return;
            if (e.target.matches && e.target.matches('#step1-role-select, [name="Step1RoleId"]')) {
                syncStep1();
            } else if (e.target.matches && e.target.matches('#step2-role-select, [name="Step2RoleId"]')) {
                syncStep2();
            }
        });
        document.addEventListener('hrms:page-ready', function () {
            init();
        });
    }

    window.__setupRequisitionRoleSync = init;

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }
    requestAnimationFrame(init);
})();
