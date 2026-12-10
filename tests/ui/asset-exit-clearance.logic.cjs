const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('./helpers/localized-vm.cjs');
const read = file => fs.readFileSync(path.resolve(__dirname, '../..', file), 'utf8');
const view = read('Pages/Dashboard/AssetExitClearance.cshtml');
const review = read('Pages/Dashboard/_AssetClearanceReview.cshtml');
const register = read('Pages/Dashboard/_AssetClearanceRegister.cshtml');

test('clearance has separate list/detail views, bottom navigation and labelled controls', () => {
  assert.match(view, /partial name="_AssetClearanceReview"/);
  assert.match(view, /partial name="_AssetClearanceRegister"/);
  assert.match(view, /<dialog[^>]*data-asset-create-dialog/);
  assert.match(view, /data-asset-create-close aria-label/);
  assert.match(review, /<footer class="clearance-footer">/);
  assert.equal((review.match(/Back to list/g) || []).length, 1);
  assert.match(review, /<details class="clearance-tools"[^>]*><summary>/);
  assert.match(register, /scope="col"/);
  assert.match(register, /Clearance pages/);
  assert.match(register, /data-clearance-review[^>]*aria-haspopup="dialog"/);
  assert.match(review, /Input.AssignmentVersion/);
  assert.match(review, /Input.ExitVersion/);
  assert.doesNotMatch(view + register + review, /Html\.Raw|onclick=|javascript:/i);
});

test('clearance styling follows theme tokens, responsive cards and visible keyboard focus', () => {
  const css = read('wwwroot/css/asset-clearance.css');
  for (const value of ['--dash-border', '--dash-surface', '--dash-ink', '--dash-blue-dark', ':focus-visible', '@media(max-width:580px)', 'clearance-decision textarea']) assert.ok(css.includes(value));
  assert.match(review, /Your clearance is read-only/);
  assert.match(review, /No payroll deduction will be made/);
  assert.match(review, /disabled="@\(open/);
});

test('confirmation cancel prevents completion and exception approval; acceptance allows submission', () => {
  function form(action, message) {
    return { dataset: { clearanceConfirm: message },
      matches(selector) { return selector === '.clearance-item-form' && !message; },
      querySelector() { return { value: action }; } };
  }
  const completion = form('complete', 'Complete?');
  const item = form('waive');
  let accepted = false;
  const messages = [];
  let submitListener;
  const page = { dataset: {}, addEventListener(name, listener, capture) {
    assert.equal(name, 'submit'); assert.equal(capture, true); submitListener = listener;
  } };
  vm.runInNewContext(read('wwwroot/js/asset-clearance.js'), {
    document: { querySelector: selector => selector === '.clearance-page' ? page : null },
    window: { confirm: message => { messages.push(message); return accepted; } }
  });
  let cancelled = 0;
  const submit = target => submitListener({ target, preventDefault() { cancelled++; } });
  [completion, item].forEach(submit);
  assert.equal(cancelled, 2); assert.equal(messages.length, 2);
  accepted = true;
  [completion, item].forEach(submit);
  assert.equal(cancelled, 2);
  const count = messages.length;
  submit(form('return'));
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
