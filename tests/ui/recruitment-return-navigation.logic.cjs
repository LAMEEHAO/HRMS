const {test} = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const root = path.resolve(__dirname, '../..');
const read = file => fs.readFileSync(path.join(root, file), 'utf8');

test('workflow forms provide a non-submitting return link alongside bottom actions', () => {
  const view = read('Pages/Dashboard/RecruitmentWorkflow.cshtml');
  assert.match(view, /<div class="company-form-actions">\s*<a data-dashboard-return class="[^"]*recruitment-return-link" href="@listUrl">← @L\["Back to list"\]<\/a>/);
  assert.doesNotMatch(view, /class="recruitment-back-navigation"/);
});

test('standard recruitment and fill-up footers use the same filter-preserving return URL', () => {
  const view = read('Pages/Dashboard/Recruitment.cshtml');
  assert.doesNotMatch(view, /class="recruitment-back-navigation"/);
  const footers = [...view.matchAll(/<footer class="recruitment-form-footer(?:\s[^\n]*?)?">([\s\S]*?)<\/footer>/g)];
  assert.equal(footers.length, 2);
  for (const [, footer] of footers)
    assert.match(footer, /^\s*<a data-dashboard-return class="[^"]*recruitment-return-link" href="@listUrl">← @L\["Back to list"\]<\/a>/);
  assert.match(read('wwwroot/css/recruitment-workflow.css'), /\.recruitment-page \.recruitment-return-link\s*\{[^}]*flex-basis: 100%/);
});
