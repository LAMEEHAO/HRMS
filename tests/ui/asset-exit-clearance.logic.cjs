const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('./helpers/localized-vm.cjs');
const read = file => fs.readFileSync(path.resolve(__dirname, '../..', file), 'utf8');
const view = read('Pages/Dashboard/AssetExitClearance.cshtml');

test('clearance has separate list/detail views, bottom navigation and labelled controls', () => {
  assert.match(view, /if\(Model.Detail is/);
  assert.match(view, /Clearance register/);
  assert.match(view, /<footer class="clearance-footer">/);
  assert.equal((view.match(/Back to list/g) || []).length, 1);
  assert.match(view, /<details class="clearance-tools"[^>]*><summary>/);
  assert.match(view, /scope="col"/);
  assert.match(view, /Clearance pages/);
  assert.match(view, /Input.AssignmentVersion/);
  assert.match(view, /Input.ExitVersion/);
  assert.doesNotMatch(view, /Html\.Raw|onclick=|javascript:/i);
});

test('clearance styling follows theme tokens, responsive cards and visible keyboard focus', () => {
  const css = read('wwwroot/css/asset-clearance.css');
  for (const value of ['--dash-border', '--dash-surface', '--dash-ink', '--dash-blue-dark', ':focus-visible', 'overflow-x:auto', '@media(max-width:580px)', 'clearance-decision textarea']) assert.ok(css.includes(value));
  assert.match(view, /Your clearance is read-only/);
  assert.match(view, /No payroll deduction will be made/);
  assert.match(view, /disabled="@\(open/);
});

test('confirmation cancel prevents completion and exception approval; acceptance allows submission', () => {
  function form(action, message) {
    return { dataset: { clearanceConfirm: message }, listeners: [],
      addEventListener(name, listener) { assert.equal(name, 'submit'); this.listeners.push(listener); },
      querySelector() { return { value: action }; } };
  }
  const completion = form('complete', 'Complete?');
  const item = form('waive');
  let accepted = false;
  const messages = [];
  vm.runInNewContext(read('wwwroot/js/asset-clearance.js'), {
    document: { querySelectorAll: selector => selector.includes('data-clearance-confirm') ? [completion] : [item] },
    window: { confirm: message => { messages.push(message); return accepted; } }
  });
  let cancelled = 0;
  for (const f of [completion, item]) f.listeners[0]({ preventDefault() { cancelled++; } });
  assert.equal(cancelled, 2); assert.equal(messages.length, 2);
  accepted = true;
  for (const f of [completion, item]) f.listeners[0]({ preventDefault() { cancelled++; } });
  assert.equal(cancelled, 2);
  item.querySelector = () => ({ value: 'return' });
  const count = messages.length; item.listeners[0]({ preventDefault() { cancelled++; } });
  assert.equal(messages.length, count);
});

test('deployment is explicit, additive and does not seed permissions or mutate payroll and employee data', () => {
  const sql = read('Database/121_AssetExitClearance.sql');
  assert.match(sql, /ApproveAssetExitClearance/);
  assert.match(sql, /BEGIN TRANSACTION/); assert.match(sql, /ROLLBACK TRANSACTION/);
  assert.doesNotMatch(sql, /(?:INSERT|UPDATE|DELETE)\s+(?:INTO\s+)?dbo\.(?:role_module_permissions|audit_logs|employees|employee_exits|users|employee_salary)\b/i);
  assert.doesNotMatch(read('Program.cs'), /121_AssetExitClearance/);
  assert.match(read('Services/DatabaseNavigationAccessMiddleware.cs'), /\["\/Dashboard\/AssetExitClearance"\] = AssetExitClearanceService.Slug/);
  assert.match(read('Services/AuditTrailCatalog.cs'), /"AssetExitClearance", "AssetExitClearanceItem"/);
});
