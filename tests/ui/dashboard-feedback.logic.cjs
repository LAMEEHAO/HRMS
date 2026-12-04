// Isolated DOM doubles: no real approvals, database writes or outbound emails.
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('./helpers/localized-vm.cjs');
const root = path.resolve(__dirname, '../..');
const dashboardScript = fs.readFileSync(path.join(root, 'wwwroot/js/dashboard.js'), 'utf8');
const toastScript = fs.readFileSync(path.join(root, 'wwwroot/js/dashboard-toasts.js'), 'utf8');
const toastCss = fs.readFileSync(path.join(root, 'wwwroot/css/dashboard-toasts.css'), 'utf8');

test('feedback restores the original full green/red banner colors without changing positioning or motion', () => {
    assert.match(toastCss, /\.hrms-toast-success\s*\{[^}]*--toast-color: #0d7042;[^}]*--toast-background: light-dark\(#eaf9f1,[^}]*--toast-border: light-dark\(#ccefdc,/);
    assert.match(toastCss, /\.hrms-toast-error\s*\{[^}]*--toast-color: #a93a34;[^}]*--toast-background: light-dark\(#fff0ef,[^}]*--toast-border: light-dark\(#f5d0cd,/);
    assert.match(toastCss, /\.hrms-toast-icon\s*\{\s*display: none;/);
    assert.doesNotMatch(toastCss, /border-left:/);
    assert.match(toastCss, /\.hrms-toast-region\s*\{[^}]*position: fixed;[^}]*right:[^}]*bottom:/);
    assert.match(toastCss, /transition: opacity 200ms ease, transform 200ms/);
});

class Element {
    constructor(classes = '') {
        this.className = classes; this.dataset = {}; this.attrs = new Map(); this.events = new Map();
        this.children = []; this.isConnected = true; this.text = ''; this.style = {};
        this.classList = {
            contains: c => this.className.split(' ').includes(c),
            add: (...v) => { this.className = [...new Set([...this.className.split(' '), ...v])].join(' '); },
            remove: (...v) => { this.className = this.className.split(' ').filter(c => !v.includes(c)).join(' '); },
            toggle: (c, yes) => yes ? this.classList.add(c) : this.classList.remove(c)
        };
    }
    set textContent(v) { this.text = v; }
    get textContent() { return this.text + this.children.map(c => c.textContent).join(''); }
    setAttribute(k, v) { this.attrs.set(k, v); }
    getAttribute(k) { return this.attrs.get(k); }
    hasAttribute(k) { return this.attrs.has(k); }
    removeAttribute(k) { this.attrs.delete(k); }
    append(...children) { for (const c of children) this.appendChild(c); }
    appendChild(c) { c.parent = this; this.children.push(c); }
    remove() { this.isConnected = false; if (this.parent) this.parent.children = this.parent.children.filter(c => c !== this); }
    contains(c) { return c === this || this.children.some(x => x.contains(c)); }
    querySelector() { return null; }
    querySelectorAll() { return []; }
    matches(selector) { return selector.split(',').some(s => s.trim().startsWith('.') && this.classList.contains(s.trim().slice(1))); }
    addEventListener(k, fn) { const list = this.events.get(k) || []; list.push(fn); this.events.set(k, list); }
    emit(k, detail = {}) { for (const fn of this.events.get(k) || []) fn({ target: this, ...detail }); }
    focus(options) { this.focusOptions = options; }
}

function toastFixture({ reduced = false } = {}) {
    const body = new Element(), events = new Element();
    let next = 0; const timers = new Map();
    const window = {
        matchMedia: () => ({ matches: reduced }), requestAnimationFrame: fn => fn(),
        setTimeout: (fn, delay) => { timers.set(++next, { fn, delay }); return next; }, clearTimeout: id => timers.delete(id)
    };
    const document = { body, createElement: () => new Element(), querySelector: () => null,
        addEventListener: (...args) => events.addEventListener(...args) };
    const context = { window, document, Date };
    vm.runInNewContext(toastScript, context);
    return { window, document, context, body, region: body.children[0], timers,
        fire(delay) { for (const [id, t] of [...timers]) if (t.delay === delay) { timers.delete(id); t.fn(); } } };
}
test('success and error feedback is safe text, dismisses on schedule, and has accessible roles', () => {
    const h = toastFixture();
    h.window.hrmsToast.show({ type: 'success', message: '<script>not executable</script>' });
    h.window.hrmsToast.show({ type: 'error', message: 'Rejected: add a comment' });
    assert.equal(h.region.children[0].getAttribute('role'), 'status');
    assert.equal(h.region.children[1].getAttribute('role'), 'alert');
    assert.ok(h.region.children[0].textContent.includes('<script>not executable</script>'));
    h.fire(5000); assert.equal(h.region.children[0].classList.contains('is-visible'), false);
    h.fire(250); assert.equal(h.region.children.length, 1);
    h.fire(8000); h.fire(250); assert.equal(h.region.children.length, 0);
});
test('hover/focus pause expiry, dismiss works, and retry remains actionable', () => {
    const h = toastFixture(); let retried = 0;
    h.window.hrmsToast.show({ type: 'error', message: 'Offline', action: () => retried++ });
    const toast = h.region.children[0];
    toast.emit('mouseenter'); assert.equal(h.timers.size, 0);
    toast.emit('focusin'); toast.emit('mouseleave'); assert.equal(h.timers.size, 0);
    toast.emit('focusout'); assert.equal(h.timers.size, 1);
    toast.children[1].children[1].emit('click'); assert.equal(retried, 1);
    h.fire(250); assert.equal(h.region.children.length, 0);
});
test('banners become toasts once while validation text and permanent notices are preserved', () => {
    const h = toastFixture(); const success = new Element('company-alert success'); success.textContent = 'Saved';
    const error = new Element('company-validation-summary'); error.textContent = 'Comment is required';
    const permanent = new Element('company-alert warning'); permanent.textContent = 'SMTP not configured'; permanent.setAttribute('data-toast-persistent', '');
    const valid = new Element('company-validation-summary validation-summary-valid'); valid.textContent = 'Ignored';
    const root = { querySelectorAll: () => [success, error, permanent, valid] };
    h.window.hrmsToast.process(root); h.window.hrmsToast.process(root);
    assert.equal(h.region.children.length, 2);
    assert.equal(error.textContent, 'Comment is required'); assert.equal(error.dataset.hrmsToastProcessed, 'true');
    assert.equal(permanent.dataset.hrmsToastProcessed, undefined); assert.equal(valid.dataset.hrmsToastProcessed, undefined);
});
test('singleton loading and duplicate feedback do not create extra regions or messages', () => {
    const h = toastFixture(); vm.runInNewContext(toastScript, h.context);
    h.window.hrmsToast.show({ message: 'Saved' }); h.window.hrmsToast.show({ message: 'Saved' });
    assert.equal(h.body.children.length, 1); assert.equal(h.region.children.length, 1);
});
test('reduced motion removes dismissed messages immediately and stacks are bounded', () => {
    const h = toastFixture({ reduced: true });
    for (let n = 0; n < 5; n++) h.window.hrmsToast.show({ message: `Message ${n}` });
    assert.equal(h.region.children.length, 4);
    h.region.children[0].children[2].emit('click'); assert.equal(h.region.children.length, 3);
});

class Form extends Element {
    matches(selector) { return selector === '[data-requisition-form]' && this.requisition || selector === '[data-interview-form]' && this.interview; }
}
function dashboardFixture({ requisition = true, interview = false, redirected = true, validation = '', anchorShift = 0, failure = false, pending = false, status = 200, scriptFailure = false } = {}) {
    const events = new Element(), shell = new Element(), main = new Element(), content = new Element(), editor = new Element();
    main.scrollTop = 640; main.scrollLeft = 0;
    main.scrollTo = ({ top, left }) => { main.scrollTop = top; main.scrollLeft = left; };
    let replaced = 0, transitions = 0, ready = 0, toastProcessed = 0, notice;
    const beforeGrid = { getBoundingClientRect: () => ({ top: 900 - main.scrollTop }) };
    const afterGrid = { getBoundingClientRect: () => ({ top: 900 + anchorShift - main.scrollTop }) };
    const form = new Form(); form.requisition = requisition; form.method = 'post'; form.action = 'https://hrms.test/Dashboard/hr/recruitment-workflow/requisitions';
    form.interview = interview;
    form.querySelector = () => beforeGrid; form.hasAttribute = name => name === 'data-smooth-submit' && !interview;
    const button = new Element(); button.name = 'action'; button.value = 'approve'; button.disabled = false;
    button.getAttribute = name => name === 'name' ? 'action' : null;
    const currentEditorPage = new Element(), nextEditorPage = new Element(); nextEditorPage.childNodes = [new Element()];
    const nextContent = new Element(); nextContent.childNodes = [new Element()];
    nextContent.querySelector = selector => selector === '[data-requisition-form]' && requisition || selector === '[data-interview-form]' && interview ? form : selector === '.recruitment-page' ? nextEditorPage : null;
    content.contains = c => c === form;
    content.replaceChildren = () => { replaced++; };
    currentEditorPage.replaceChildren = () => { replaced++; };
    content.querySelector = selector => selector === '.recruitment-page' ? currentEditorPage : selector === '[data-requisition-form] .company-form-grid' ? afterGrid : selector === '#requisition-editor' ? editor : selector === '.company-validation-summary' ? { textContent: validation, dataset: { hrmsToastProcessed: 'true' } } : null;
    shell.querySelector = selector => selector === '.dashboard-main' ? main : selector === '.dashboard-page-content' ? content : null;
    const document = {
        body: { style: {}, appendChild(script) { script.onerror(); } },
        createElement: () => new Element(),
        querySelector: selector => selector === '[data-dashboard-shell]' ? shell : null, querySelectorAll: () => [],
        documentElement: { dataset: {} }, activeElement: button,
        addEventListener: (...args) => events.addEventListener(...args),
        dispatchEvent: event => { if (event.type === 'hrms:page-ready') ready++; events.emit(event.type, event); },
        importNode: node => node,
        startViewTransition: fn => { transitions++; fn(); return { finished: Promise.resolve(), updateCallbackDone: Promise.resolve() }; }
    };
    const nextDocument = { title: 'Requisition', scripts: scriptFailure ? [{ type: '', src: 'https://hrms.test/js/missing.js', textContent: '' }] : [], querySelector: () => nextContent };
    const requests = []; let resolveRequest;
    const response = { ok: status >= 200 && status < 300, status, redirected, url: form.action + '?mode=view&id=11', text: async () => '<html>' };
    const window = {
        location: { href: form.action, origin: 'https://hrms.test', pathname: new URL(form.action).pathname, reload() { this.reloaded = true; }, assign: () => { throw new Error('Unexpected full navigation'); } },
        history: { state: {}, replaceState() {}, pushState() {} }, localStorage: { getItem: () => null },
        matchMedia: () => ({ matches: false }), requestAnimationFrame: fn => fn(), addEventListener() {},
        fetch: async (url, options) => {
            requests.push(options); if (failure) throw new Error('Offline');
            if (pending) return new Promise(resolve => { resolveRequest = resolve; });
            return response;
        },
        hrmsToast: { process: () => toastProcessed++, show: options => { notice = options; return { dismiss() {} }; } }
    };
    vm.runInNewContext(dashboardScript, {
        window, document, URL, URLSearchParams, HTMLFormElement: Form, AbortController,
        MutationObserver: class { observe() {} disconnect() {} },
        DOMParser: class { parseFromString() { return nextDocument; } }, CustomEvent: class { constructor(type, options) { this.type = type; this.detail = options.detail; } },
        FormData: class extends Map { constructor() { super([['__RequestVerificationToken', 'test-token']]); } append(k, v) { this.set(k, v); } }
    });
    return { main, editor, button, form, requests, window,
        submit() { events.emit('submit', { target: form, submitter: button, preventDefault() {} }); },
        navigate() {
            const link = new Element(); link.href = 'https://hrms.test/Dashboard/hr/module/employee-list';
            link.closest = selector => selector === 'a[href]' ? link : null;
            events.emit('click', { target: link, button: 0, preventDefault() {} });
        },
        stats: () => ({ replaced, transitions, ready, toastProcessed, notice }),
        resolve() { resolveRequest(response); }, flush: () => new Promise(resolve => setImmediate(resolve)) };
}
test('approval redirect stays at the editor without whole-page transitions; action and anti-forgery token are retained', async () => {
    const h = dashboardFixture(); h.submit(); await h.flush();
    assert.equal(h.main.scrollTop, 640); assert.equal(h.stats().transitions, 0);
    assert.equal(h.stats().replaced, 1); assert.equal(h.stats().ready, 1); assert.equal(h.stats().toastProcessed, 1);
    assert.equal(h.requests[0].body.get('action'), 'approve'); assert.equal(h.requests[0].body.get('__RequestVerificationToken'), 'test-token');
    assert.equal(h.editor.focusOptions.preventScroll, true);
});
test('status-row height changes preserve the visible request fields, rather than the page top', async () => {
    const h = dashboardFixture({ anchorShift: 32 }); h.submit(); await h.flush();
    assert.equal(h.main.scrollTop, 672); assert.equal(932 - h.main.scrollTop, 260);
});
test('interview marker opts into smooth draft saving without a separate submit attribute', async () => {
    const h = dashboardFixture({ requisition: false, interview: true }); h.submit(); await h.flush();
    assert.equal(h.requests.length, 1); assert.equal(h.main.scrollTop, 640);
    assert.equal(h.stats().transitions, 0); assert.equal(h.stats().ready, 1);
    assert.equal(h.requests[0].body.get('__RequestVerificationToken'), 'test-token');
});
test('rejected validation keeps the viewport and focuses without scrolling', async () => {
    const h = dashboardFixture({ redirected: false, validation: 'Comment required' }); h.submit(); await h.flush();
    assert.equal(h.main.scrollTop, 640); assert.equal(h.stats().transitions, 0); assert.equal(h.stats().ready, 1);
});
test('other dashboard forms retain their redirect navigation behavior', async () => {
    const h = dashboardFixture({ requisition: false }); h.submit(); await h.flush();
    assert.equal(h.main.scrollTop, 0); assert.equal(h.stats().transitions, 1);
});
test('failed save keeps the form and scroll; duplicate clicks cannot submit twice', async () => {
    const h = dashboardFixture({ failure: true }); h.submit(); h.submit(); await h.flush();
    assert.equal(h.requests.length, 1); assert.equal(h.stats().replaced, 0); assert.equal(h.main.scrollTop, 640);
    assert.equal(h.stats().notice.type, 'error'); assert.equal(h.button.disabled, false);
    h.submit(); await h.flush(); assert.equal(h.requests.length, 2, 'Dismissable connection messages must not block the next attempt');
});
test('scroll is restored immediately before page-ready and delayed scripts cannot move it to the top', async () => {
    const h = dashboardFixture({ pending: true }); h.submit();
    assert.equal(h.stats().replaced, 0); assert.equal(h.button.disabled, true);
    h.resolve(); await h.flush(); assert.equal(h.main.scrollTop, 640); assert.equal(h.stats().ready, 1);
});

for (const [status, title] of [[401, 'Sign-in required'], [403, 'Access unavailable'], [404, 'Page unavailable']]) {
    test(`navigation ${status} preserves the current page and shows access information, not a connection failure`, async () => {
        const h = dashboardFixture({ status }); h.navigate(); await h.flush();
        assert.equal(h.stats().replaced, 0); assert.equal(h.stats().notice.type, 'warning');
        assert.equal(h.stats().notice.title, title); assert.equal(h.stats().notice.action, null);
        assert.doesNotMatch(h.stats().notice.message, /server did not respond/i);
        assert.equal(h.main.classList.contains('is-navigating'), false);
    });
}
test('HTTP server failures offer retry without claiming the server did not respond', async () => {
    const h = dashboardFixture({ status: 500 }); h.navigate(); await h.flush();
    assert.equal(h.stats().replaced, 0); assert.equal(h.stats().notice.title, 'Page could not open');
    assert.match(h.stats().notice.message, /server could not open/); assert.equal(typeof h.stats().notice.action, 'function');
});
test('a real network failure retains the connection warning and retry', async () => {
    const h = dashboardFixture({ failure: true }); h.navigate(); await h.flush();
    assert.equal(h.stats().replaced, 0); assert.equal(h.stats().notice.title, 'Connection interrupted');
    assert.equal(typeof h.stats().notice.action, 'function');
});
test('a failed page script identifies the partially loaded page instead of a lost connection', async () => {
    const h = dashboardFixture({ scriptFailure: true }); h.navigate(); await h.flush();
    assert.equal(h.stats().replaced, 1); assert.equal(h.stats().notice.title, 'Page controls unavailable');
    assert.equal(h.stats().notice.type, 'warning'); assert.equal(h.stats().notice.actionLabel, 'Reload page');
    h.stats().notice.action(); assert.equal(h.window.location.reloaded, true);
});
test('the no-toast fallback also presents denied navigation as a polite warning', async () => {
    const h = dashboardFixture({ status: 403 }); delete h.window.hrmsToast;
    h.navigate(); await h.flush();
    const notice = h.main.children[0];
    assert.equal(notice.dataset.noticeType, 'warning'); assert.equal(notice.getAttribute('role'), 'status');
    assert.match(notice.textContent, /Access unavailable/); assert.doesNotMatch(notice.textContent, /Connection interrupted/);
});
