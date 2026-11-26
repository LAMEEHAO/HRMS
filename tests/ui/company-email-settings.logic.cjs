const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const root = path.resolve(__dirname, '../..');
const read = rel => fs.readFileSync(path.join(root, rel), 'utf8');

test('Company and Global Settings UI includes Outgoing Sender Email card, editor, test email, and masked password', () => {
  const view = read('Pages/Dashboard/SystemParameterSetup.cshtml');
  for (const marker of [
    'OUTGOING_EMAIL_SENDER',
    'asp-route-mode="edit-email"',
    'asp-page-handler="SaveEmailSettings"',
    'asp-page-handler="ResetEmailSettings"',
    'asp-page-handler="SendTestEmail"',
    'data-email-smtp-toggle',
    'data-email-smtp-fields',
    'asp-for="EmailInput.FromEmail"',
    'asp-for="EmailInput.FromName"',
    'asp-for="EmailInput.ReplyTo"',
    'asp-for="EmailInput.SmtpHost"',
    'asp-for="EmailInput.SmtpPort"',
    'asp-for="EmailInput.SmtpPassword" type="password" value=""'
  ]) {
    assert.ok(view.includes(marker), `Missing marker in SystemParameterSetup.cshtml: ${marker}`);
  }
  assert.doesNotMatch(view, /EncryptedSmtpPassword/, 'Razor view must never reference EncryptedSmtpPassword');
});

test('Program.cs always registers DB-aware SmtpHrmsEmailSender and all outgoing mailers pass CompanyId', () => {
  const program = read('Program.cs');
  assert.match(program, /AddScoped<ICompanyEmailSettingsService,\s*CompanyEmailSettingsService>/);
  assert.match(program, /AddScoped<IHrmsEmailSender,\s*SmtpHrmsEmailSender>/);
  assert.doesNotMatch(program, /AddScoped<IHrmsEmailSender,\s*NotConfiguredEmailSender>/);

  assert.match(read('Services/NotificationWorker.cs'), /CompanyId:\s*recipient\.CompanyId/);
  assert.match(read('Services/RecruitmentMessaging.cs'), /CompanyId:\s*row\.CompanyId/);
  assert.match(read('Services/RecruitmentMessaging.cs'), /CompanyId:\s*company/);
  assert.match(read('Services/PasswordLinkService.cs'), /CompanyId:\s*home/);
  assert.match(read('Pages/Learning/TeamTraining.cshtml.cs'), /CompanyId:\s*companyId\.Value/);
  assert.match(read('Pages/Accounting/Document.cshtml.cs'), /SafeName\(Doc\.DocNo\)\s*\+\s*"\.pdf",\s*CompanyId/s);
});

test('password-visibility.js toggles custom SMTP fields section cleanly', () => {
  const fields = { hidden: true };
  let changeHandler = null;
  const checkbox = {
    checked: false,
    closest() { return { querySelector(sel) { return sel === '[data-email-smtp-fields]' ? fields : null; } }; },
    addEventListener(ev, fn) { if (ev === 'change') changeHandler = fn; }
  };
  vm.runInNewContext(read('wwwroot/js/password-visibility.js'), {
    document: {
      querySelectorAll(sel) {
        if (sel === '[data-email-smtp-toggle]') return [checkbox];
        return [];
      }
    },
    t: s => s
  });
  assert.equal(fields.hidden, true);
  checkbox.checked = true;
  changeHandler();
  assert.equal(fields.hidden, false);
  checkbox.checked = false;
  changeHandler();
  assert.equal(fields.hidden, true);
});

test('zh-CN and ms admin.json are valid JSON with Outgoing Sender Email translations', () => {
  for (const rel of ['Resources/i18n/zh-CN/admin.json', 'Resources/i18n/ms/admin.json']) {
    const parsed = JSON.parse(read(rel));
    for (const key of ['Outgoing Sender Email', 'Sender email address', 'Use custom SMTP account for this company', 'Save email settings', 'Send test']) {
      assert.ok(typeof parsed[key] === 'string' && parsed[key].length > 0, `${rel} missing translation for "${key}"`);
    }
  }
});
