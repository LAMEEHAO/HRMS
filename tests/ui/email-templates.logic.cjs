const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('./helpers/localized-vm.cjs');
const read = file => fs.readFileSync(path.resolve(__dirname, '../..', file), 'utf8');
const view = read('Pages/Dashboard/_EmailTemplateEditor.cshtml');

test('templates separate register/editor, use safe sandbox previews and keep bottom navigation', () => {
  for (const value of ['Global fallback · all companies', 'Supported placeholders', 'Version history', 'Restore default as draft', 'Publish saved draft', 'Copy as draft', 'Fictional data only', 'Revert to global', 'Global wording · read only']) assert.ok(view.includes(value));
  assert.match(view, /if\(Model.Selected is/);
  assert.match(view, /sandbox="" referrerpolicy="no-referrer" srcdoc="@preview.Html"/);
  assert.match(view, /aria-label="@L\["Message formatting"\]"/);
  assert.equal((view.match(/Back to templates/g) || []).length, 1);
  assert.doesNotMatch(view, /Html\.Raw|contenteditable|onclick=|javascript:/i);
});

test('draft/publish actions and placeholders remain permission-gated and responsive', () => {
  assert.match(view, /Model.Access.CanEdit/); assert.match(view, /Model.Access.CanApprove && selected.Draft/);
  assert.match(view, /Input.Version/); assert.match(view, /Template history pages/);
  const css = read('wwwroot/css/email-templates.css');
  for (const value of ['--dash-border', '--dash-surface', '--dash-ink', ':focus-visible', '@media(max-width:620px)', 'overflow-x:auto']) assert.ok(css.includes(value));
});

test('formatting toolbar inserts safe source text, links on a separate line, and confirms publication/cancellation', () => {
  const buttons = {};
  function button(dataset) { return { dataset, addEventListener(event, fn) { this.click = fn; } }; }
  const body = { value: 'Hello', selectionStart: 0, selectionEnd: 5, readOnly: false,
    setRangeText(text, start, end) { this.value = this.value.slice(0, start) + text + this.value.slice(end); this.selectionStart = this.selectionEnd = start + text.length; },
    setSelectionRange(start, end) { this.selectionStart = start; this.selectionEnd = end; }, dispatchEvent() {}, focus() {} };
  const bold = button({ emailFormat: 'bold' }), link = button({ emailPlaceholder: 'ActionLink' });
  const form = { dataset: { emailConfirm: 'Publish system-wide?' }, addEventListener(event, fn) { this.submit = fn; } };
  let accepted = false, prevented = 0;
  vm.runInNewContext(read('wwwroot/js/email-templates.js'), { document: {
    getElementById: () => body,
    querySelectorAll: selector => selector.includes('placeholder') ? [link] : selector.includes('format') ? [bold] : [form]
  }, Event: function () {}, window: { confirm: () => accepted } });
  bold.click(); assert.equal(body.value, '**Hello**');
  link.click(); assert.match(body.value, /\n\{\{ActionLink\}\}\n/);
  form.submit({ preventDefault() { prevented++; } }); assert.equal(prevented, 1);
  accepted = true; form.submit({ preventDefault() { prevented++; } }); assert.equal(prevented, 1);
  body.readOnly = true; const prior = body.value; bold.click(); assert.equal(body.value, prior);
});

test('manual migration publishes nothing, broadens no grants and is never run by startup', () => {
  const sql = read('Database/123_SystemEmailTemplates.sql');
  for (const value of ['ApproveSystemEmailTemplates', 'BEGIN TRANSACTION', 'ROLLBACK TRANSACTION', 'TR_system_email_version_immutable', 'TR_system_email_template_owner']) assert.ok(sql.includes(value));
  assert.doesNotMatch(sql, /(?:INSERT|UPDATE|DELETE)\s+(?:INTO\s+)?dbo\.(?:role_module_permissions|audit_logs|employees|users|email_outbox)\b/i);
  assert.doesNotMatch(read('Program.cs'), /123_SystemEmailTemplates/);
  assert.match(read('Services/DatabaseNavigationAccessMiddleware.cs'), /\["\/Dashboard\/EmailTemplates"\] = EmailTemplateAdminService.Slug/);
});
