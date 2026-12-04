const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('./helpers/localized-vm.cjs');
const path = require('node:path');
const root = path.resolve(__dirname, '../..');
const script = fs.readFileSync(path.join(root, 'wwwroot/js/dashboard.js'), 'utf8');
const start = script.indexOf('    const syncSidebarSelection = ');
const finish = script.indexOf('    syncSidebarSelection(new URL(window.location.href));', start);
assert.ok(start >= 0 && finish > start);
function classes(initial = []) {
  const values = new Set(initial);
  return { add: v => values.add(v), contains: v => values.has(v), toggle: (v, enabled) => enabled ? values.add(v) : values.delete(v) };
}
function fixture(slugs) {
  const groups = new Map();
  const links = slugs.map(([slug, parent]) => {
    if (parent && !groups.has(parent)) {
      const group = { open: false, classList: classes(), submenu: { inert: true } };
      group.summary = { classList: classes(), attrs: {}, closest: () => group, setAttribute(k,v) { this.attrs[k]=v; } };
      group.querySelector = selector => selector === '.nav-submenu' ? group.submenu : group.summary;
      groups.set(parent, group);
    }
    return { slug, href: `http://localhost/Dashboard/system-developer${slug ? '/module/' + slug : ''}`, classList: classes(), attrs: {}, closest: () => groups.get(parent), setAttribute(k,v) { this.attrs[k]=v; }, removeAttribute(k) { delete this.attrs[k]; } };
  });
  const shell = {
    classList: classes(),
    querySelectorAll: selector => selector.includes('a[href]') ? links
      : selector === '.nav-group-summary' ? [...groups.values()].map(g => g.summary) : []
  };
  const source = (slug, dashboard = false) => ({ querySelector: () => ({ dataset: { sidebarCurrentModule: slug, sidebarIsDashboard: String(dashboard) } }) });
  const accordionWorkspace = script.match(/const accordionWorkspace = '([^']+)'/)[1];
  const context = { URL, shell, accordionWorkspace, pageContent: source(''), window: { location: { origin: 'http://localhost' } }, revealActiveNavLink() {} };
  vm.createContext(context);
  vm.runInContext(script.slice(start, finish) + '\nthis.select = syncSidebarSelection;', context);
  return { links, groups, source, select: (url, slug, dashboard) => context.select(new URL(url, 'http://localhost'), source(slug,dashboard)) };
}
test('dedicated module destinations remain selected after menu redirects', () => {
  const pages = [
    ['my-leave', 'leave', '/Leave/MyLeave?scope=own'],
    ['payroll-setup', 'payroll', '/Payroll/PayrollSetup'],
    ['my-training', 'learning', '/Learning/Player?courseId=5'],
    ['acc-suppliers', 'accounting', '/Accounting/Contacts?kind=supplier'],
    ['asset-maintenance', 'assets', '/Dashboard/system-developer/assets/asset-maintenance?Mode=detail&Id=5'],
    ['my-scorecard', 'appraisal', '/Dashboard/system-developer/appraisal/my-scorecard?Mode=view&Id=9'],
    ['employee-list', 'employees', '/Dashboard/system-developer/employee-directory/company'],
    ['recruitment-offers', 'recruitment', '/Dashboard/system-developer/recruitment/offers?Id=3']
  ];
  const f = fixture(pages.map(([slug,parent]) => [slug,parent]));
  for (const [slug,parent,url] of pages) {
    f.select(url, slug);
    assert.deepEqual(f.links.filter(a=>a.classList.contains('active')).map(a=>a.slug), [slug]);
    assert.equal(f.links.find(a=>a.slug===slug).attrs['aria-current'], 'page');
    assert.deepEqual([...f.groups].filter(([,g])=>g.summary.classList.contains('active')).map(([name])=>name), [parent]);
    const group = f.groups.get(parent);
    assert.equal(group.open, true);
    assert.equal(group.classList.contains('sb-expanded'), true);
    assert.equal(group.submenu.inert, false);
    assert.equal(group.summary.attrs['aria-expanded'], 'true');
  }
});
test('platform and company editors do not highlight the other scope', () => {
  const f=fixture([['platform-access-rights','setup'],['access-right-setup','setup'],['system-parameter-global','setup'],['system-parameter-company','setup']]);
  for(const slug of f.links.map(a=>a.slug)) {
    f.select('/Dashboard/system-developer/module/system-parameter-setup?ParameterScope=global',slug);
    assert.deepEqual(f.links.filter(a=>a.classList.contains('active')).map(a=>a.slug),[slug]);
  }
});
test('dashboard and pages with no menu owner clear the previous selection', () => {
  const f=fixture([['',null],['my-leave','leave']]);
  f.select('/Leave/MyLeave','my-leave');
  f.select('/Dashboard/system-developer','',true);
  assert.deepEqual(f.links.filter(a=>a.attrs['aria-current']==='page').map(a=>a.slug),['']);
  f.select('/Dashboard/system-developer/notifications','');
  assert.equal(f.links.some(a=>a.classList.contains('active')),false);
  assert.equal([...f.groups.values()].some(g=>g.summary.classList.contains('active')),false);
});
test('layout publishes page identity and both navigation update paths consume it', () => {
  const layout=fs.readFileSync(path.join(root,'Pages/Shared/_DashboardLayout.cshtml'),'utf8');
  assert.ok(layout.includes('data-sidebar-current-module="@currentModule"'));
  assert.equal(script.split('syncSidebarSelection(responseUrl, nextDocument);').length-1,2);
});

test('direct sidebar links remain selected when their module has no redirect link', () => {
  const f = fixture([['my-interviews', 'recruitment']]);
  f.links[0].href = 'http://localhost/Dashboard/Interviews?roleDashboard=system-developer';
  f.select('/Dashboard/Interviews?Id=12', 'interview-schedules');
  assert.equal(f.links[0].attrs['aria-current'], 'page');
  assert.equal(f.groups.get('recruitment').summary.classList.contains('active'), true);
});

test('moved personal and team pages select their new workspace without changing URLs', () => {
  const f = fixture([['my-profile','space'],['my-leave','space'],['my-payslip','space'],['my-interviews','space'],['my-scorecard','space'],['my-training','space'],['my-assets','space'],['team-employee-list','team'],['team-leave','team'],['team-scorecards','team'],['team-training','team'],['team-assets','team'],['corporate-kpi','admin']]);
  for (const [slug,parent] of [['my-leave','space'],['my-scorecard','space'],['team-scorecards','team'],['team-assets','team'],['corporate-kpi','admin']]) {
    f.select('/Dashboard/employee/module/'+slug, slug);
    assert.equal(f.groups.get(parent).summary.classList.contains('active'), true);
    assert.deepEqual(f.links.filter(a=>a.attrs['aria-current']==='page').map(a=>a.slug),[slug]);
  }
});
