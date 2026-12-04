const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('./helpers/localized-vm.cjs');

const root = path.resolve(__dirname, '../..');
const dashboardScript = fs.readFileSync(path.join(root, 'wwwroot/js/dashboard.js'), 'utf8');

function extractIsDashboardUrl() {
    const start = dashboardScript.indexOf('    const isDashboardUrl = ');
    const finish = dashboardScript.indexOf('    const captureScrollState = ', start);
    assert.ok(start >= 0 && finish > start, 'isDashboardUrl block should exist in dashboard.js');
    const context = {
        window: { location: { origin: 'https://hrms.test' } },
        URL
    };
    vm.createContext(context);
    vm.runInContext(dashboardScript.slice(start, finish) + '\nthis.isDashboardUrl = isDashboardUrl;', context);
    return context.isDashboardUrl;
}

class DomElement {
    constructor(classes = '') {
        this.className = classes;
        this.dataset = {};
        this.attrs = new Map();
        this.events = new Map();
        this.children = [];
        this.childNodes = [];
        this.isConnected = true;
        this.textContent = '';
        this.style = {};
        this.classList = {
            contains: (c) => this.className.split(/\s+/).includes(c),
            add: (...v) => { this.className = [...new Set([...this.className.split(/\s+/).filter(Boolean), ...v])].join(' '); },
            remove: (...v) => { this.className = this.className.split(/\s+/).filter((c) => !v.includes(c)).join(' '); },
            toggle: (c, yes) => (yes ? this.classList.add(c) : this.classList.remove(c))
        };
    }
    setAttribute(k, v) { this.attrs.set(k, String(v)); }
    getAttribute(k) { return this.attrs.get(k) ?? null; }
    hasAttribute(k) { return this.attrs.has(k); }
    removeAttribute(k) { this.attrs.delete(k); }
    append(...nodes) { this.children.push(...nodes); }
    appendChild(node) { this.children.push(node); }
    addEventListener(type, fn) {
        const list = this.events.get(type) || [];
        list.push(fn);
        this.events.set(type, list);
    }
    emit(type, detail = {}) {
        for (const fn of this.events.get(type) || []) {
            fn({ target: this, ...detail });
        }
    }
    closest() { return null; }
    querySelector() { return null; }
    querySelectorAll() { return []; }
    matches() { return false; }
    focus() {}
    scrollTo() {}
    replaceChildren(...nodes) { this.children = nodes; }
}

test('isDashboardUrl allows smooth-navigable LMS pages and excludes full-page LMS tools and exports', () => {
    const isDashboardUrl = extractIsDashboardUrl();

    const smoothRoutes = [
        'https://hrms.test/Dashboard/hr/module/courses-training',
        'https://hrms.test/Learning/Manage',
        'https://hrms.test/Learning/Catalog?category=Safety',
        'https://hrms.test/Learning/MyTraining',
        'https://hrms.test/Learning/AssignUsers?courseId=12',
        'https://hrms.test/Learning/Records?view=learners&PageNumber=2',
        'https://hrms.test/Learning/Audit?PageNumber=2',
        'https://hrms.test/Learning/SharedLibrary?tab=report',
        'https://hrms.test/Learning/TeamTraining',
        'https://hrms.test/Learning/Player?courseId=12',
        'https://hrms.test/Learning/SharedAudience?courseId=12'
    ];
    for (const url of smoothRoutes) {
        assert.equal(isDashboardUrl(new URL(url)), true, `Expected smooth navigation for ${url}`);
    }

    const fullReloadRoutes = [
        'https://hrms.test/Learning/Quiz?courseId=12',
        'https://hrms.test/Learning/Certificate?certificateId=9',
        'https://hrms.test/Learning/CourseEdit?id=12',
        'https://hrms.test/Learning/SharedCourseEdit?id=12',
        'https://hrms.test/Learning/Records?handler=ExportCsv&view=learners',
        'https://hrms.test/Learning/Audit?handler=ExportCsv',
        'https://other.example/Learning/Manage'
    ];
    for (const url of fullReloadRoutes) {
        assert.equal(isDashboardUrl(new URL(url)), false, `Expected full reload exclusion for ${url}`);
    }
});

test('sidebar navigation redirecting from /Dashboard/.../module/courses-training to /Learning/Manage completes in 1 fetch without location.assign', async () => {
    const docEvents = new DomElement();
    const shell = new DomElement();
    const main = new DomElement();
    const pageContent = new DomElement();
    const nextContent = new DomElement();
    nextContent.childNodes = [new DomElement()];
    let assignCalls = 0;
    let fetchCalls = 0;

    shell.querySelector = (sel) => (sel === '.dashboard-main' ? main : sel === '.dashboard-page-content' ? pageContent : null);
    const document = {
        body: new DomElement(),
        documentElement: { dataset: {} },
        title: 'Dashboard',
        createElement: () => new DomElement(),
        querySelector: (sel) => (sel === '[data-dashboard-shell]' ? shell : null),
        querySelectorAll: () => [],
        importNode: (node) => node,
        addEventListener: (...args) => docEvents.addEventListener(...args),
        dispatchEvent: (evt) => { docEvents.emit(evt.type, evt); return true; }
    };
    const nextDocument = {
        title: 'Course Management - HRMS',
        scripts: [],
        querySelector: (sel) => (sel === '.dashboard-page-content' ? nextContent : null)
    };
    const window = {
        location: {
            href: 'https://hrms.test/Dashboard/hr',
            origin: 'https://hrms.test',
            pathname: '/Dashboard/hr',
            search: '',
            assign() { assignCalls++; }
        },
        history: { state: {}, replaceState() {}, pushState() {} },
        localStorage: { getItem: () => null },
        matchMedia: () => ({ matches: false }),
        requestAnimationFrame: (fn) => fn(),
        addEventListener() {},
        fetch: async () => {
            fetchCalls++;
            return {
                ok: true,
                status: 200,
                redirected: true,
                url: 'https://hrms.test/Learning/Manage',
                headers: { get: (name) => (name.toLowerCase() === 'content-type' ? 'text/html; charset=utf-8' : null) },
                text: async () => '<html></html>'
            };
        }
    };

    vm.runInNewContext(dashboardScript, {
        window,
        document,
        URL,
        URLSearchParams,
        HTMLFormElement: DomElement,
        AbortController,
        MutationObserver: class { observe() {} disconnect() {} },
        DOMParser: class { parseFromString() { return nextDocument; } },
        CustomEvent: class { constructor(type, opts) { this.type = type; this.detail = opts?.detail; } },
        FormData
    });

    const link = new DomElement();
    link.href = 'https://hrms.test/Dashboard/hr/module/courses-training';
    link.closest = (sel) => (sel === 'a[href]' ? link : null);
    docEvents.emit('click', { target: link, button: 0, preventDefault() {} });
    await new Promise((r) => setImmediate(r));

    assert.equal(fetchCalls, 1);
    assert.equal(assignCalls, 0);
    assert.equal(pageContent.children.length, 1);
    assert.equal(document.title, 'Course Management - HRMS');
});

test('learning.css is preloaded in _DashboardLayout head and removed from all LMS view bodies', () => {
    const layout = fs.readFileSync(path.join(root, 'Pages/Shared/_DashboardLayout.cshtml'), 'utf8');
    const headMatch = layout.match(/<head>([\s\S]*?)<\/head>/i);
    assert.ok(headMatch, '_DashboardLayout.cshtml should contain <head>');
    assert.match(headMatch[1], /href="~\/css\/learning\.css"/, 'learning.css should be linked in <head>');

    const learningDir = path.join(root, 'Pages/Learning');
    for (const file of fs.readdirSync(learningDir).filter((f) => f.endsWith('.cshtml'))) {
        const content = fs.readFileSync(path.join(learningDir, file), 'utf8');
        assert.doesNotMatch(content, /learning\.css/, `${file} must not duplicate learning.css inside @RenderBody()`);
    }

    const recordsView = fs.readFileSync(path.join(learningDir, 'Records.cshtml'), 'utf8');
    const auditView = fs.readFileSync(path.join(learningDir, 'Audit.cshtml'), 'utf8');
    assert.match(recordsView, /<a\b[^>]*data-smooth-navigation="off"[^>]*asp-page-handler="ExportCsv"/);
    assert.match(auditView, /<a\b[^>]*data-smooth-navigation="off"[^>]*asp-page-handler="ExportCsv"/);
});

test('smooth-navigable LMS views avoid global const/let redeclaration and DOMContentLoaded-only traps', () => {
    const assignView = fs.readFileSync(path.join(root, 'Pages/Learning/AssignUsers.cshtml'), 'utf8');
    assert.doesNotMatch(assignView, /^    (const|let) (assignL10n|assignStatusFilter|rosterStatusFilter|rosterVersionFilter)\b/m);
    assert.match(assignView, /if \(document\.readyState === 'loading'\)/);

    const sharedAudienceView = fs.readFileSync(path.join(root, 'Pages/Learning/SharedAudience.cshtml'), 'utf8');
    assert.doesNotMatch(sharedAudienceView, /^    const sharedAudienceL10n\b/m);
    assert.match(sharedAudienceView, /if \(document\.readyState === 'loading'\)/);

    const manageView = fs.readFileSync(path.join(root, 'Pages/Learning/Manage.cshtml'), 'utf8');
    const sharedLibraryView = fs.readFileSync(path.join(root, 'Pages/Learning/SharedLibrary.cshtml'), 'utf8');
    assert.match(manageView, /window\.__hrmsLmsTooltipBound/);
    assert.match(sharedLibraryView, /window\.__hrmsLmsTooltipBound/);
});
