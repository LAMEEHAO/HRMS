const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('./helpers/localized-vm.cjs');
const read = file => fs.readFileSync(path.join(__dirname, '../..', file), 'utf8');

class Element {
    constructor(tag = 'div', attrs = {}) { this.tagName = tag; this.attrs = { ...attrs }; this.children = []; this.dataset = {}; this.events = {}; this.hidden = false; this.className = ''; this.text = ''; this.isConnected = true; }
    setAttribute(name, value) { this.attrs[name] = String(value); }
    getAttribute(name) { return this.attrs[name] ?? null; }
    get classList() { return { add: x => { this.className = [...new Set([...this.className.split(' '), x])].join(' '); }, remove: x => { this.className = this.className.split(' ').filter(c => c !== x).join(' '); }, contains: x => this.className.split(' ').includes(x) }; }
    set textContent(value) { this.text = value; this.children = []; }
    get textContent() { return this.text + this.children.map(x => x.textContent).join(''); }
    append(...elements) { for (const el of elements) { el.parent = this; el.document = this.document; this.children.push(el); } }
    replaceChildren(...elements) { for (const el of this.children) el.parent = null; this.children = []; this.text = ''; this.append(...elements); }
    hasChildNodes() { return this.children.length > 0; }
    matches(selector) {
        if (selector.startsWith('.')) return this.classList.contains(selector.slice(1));
        const attr = selector.match(/^\[([^=\]]+)(?:="([^"]*)")?\]$/);
        if (attr) { if (attr[1] === 'data-notification-id') return this.dataset.notificationId !== undefined; return Object.hasOwn(this.attrs, attr[1]) && (attr[2] === undefined || this.attrs[attr[1]] === attr[2]); }
        return this.tagName === selector;
    }
    querySelectorAll(selector) { return this.children.flatMap(x => [...(x.matches(selector) ? [x] : []), ...x.querySelectorAll(selector)]); }
    querySelector(selector) { return this.querySelectorAll(selector)[0] || null; }
    closest(selector) { return this.matches(selector) ? this : this.parent?.closest(selector) ?? null; }
    contains(el) { return el === this || this.children.some(x => x.contains(el)); }
    addEventListener(event, fn) { (this.events[event] ??= []).push(fn); }
    async fire(event, detail = {}) { for (const fn of this.events[event] || []) await fn({ target: this, ...detail }); }
    focus() { this.document.activeElement = this; this.document.fire('focusin', { target: this }); }
    cloneNode() { const result = new Element(this.tagName, this.attrs); result.text = this.text; result.append(...this.children.map(x => x.cloneNode(true))); return result; }
}
function fixture({ reduced = false } = {}) {
    const document = new Element('document'); document.document = document; document.activeElement = null;
    document.createElement = tag => { const el = new Element(tag); el.document = document; return el; };
    document.createElementNS = (_, tag) => document.createElement(tag);
    document.body = document.createElement('body');
    const el = (tag, attr, parent = document) => { const n = document.createElement(tag); if (attr) n.setAttribute(attr, ''); parent.append(n); return n; };
    function root(id, notification) {
        const root = el('div', 'data-header-panel-root');
        const toggle = el('button', 'data-header-panel-toggle', root); toggle.setAttribute('aria-expanded', 'false');
        const panel = el('section', 'data-header-panel', root); panel.id = id; panel.hidden = true;
        const close = el('button', 'data-header-panel-close', panel);
        if (notification) {
            root.setAttribute('data-notification-root', ''); root.dataset = { notificationUrl: '/Dashboard/test/notifications', token: 'fixture-csrf' };
            toggle.setAttribute('data-notification-toggle', ''); panel.className = 'notification-dropdown';
            el('span', 'data-notification-count', root); el('p', 'data-notification-status', panel);
            el('button', 'data-notification-read-all', panel);
            for (const value of ['unread', 'all']) { const tab = el('button', 'data-notification-tab', panel); tab.dataset.notificationTab = value; tab.setAttribute('data-notification-tab', value); }
            el('div', 'data-notification-list', panel);
        }
        return { root, toggle, panel, close };
    }
    const bell = root('notification-dropdown', true), help = root('dashboard-help-panel');
    const source = el('template', 'data-dashboard-help-content'); source.content = new Element('fragment'); source.content.text = 'Help on page one';
    const target = el('div', 'data-help-panel-content', help.panel);
    const timers = new Map(); let tid = 0;
    const setTimeout = (fn, ms) => { timers.set(++tid, { fn, ms }); return tid; };
    const window = { matchMedia: () => ({ matches: reduced }), addEventListener: (...args) => document.addEventListener('window:' + args[0], args[1]) };
    document.dispatchEvent = event => document.fire(event.type, event);
    const context = { window, document, setTimeout, clearTimeout: id => timers.delete(id), CustomEvent: class { constructor(type, data) { this.type = type; Object.assign(this, data); } }, URL, URLSearchParams, Date, location: { origin: 'https://hrms.test' }, setInterval: () => 1, clearInterval() {} };
    vm.runInNewContext(read('wwwroot/js/dashboard-panels.js'), context);
    return { ...context, context, bell, help, source, target, el, timers, flushTimers() { for (const [id, t] of [...timers]) { timers.delete(id); t.fn(); } } };
}
const settle = async () => { for (let i = 0; i < 15; i++) await Promise.resolve(); };
async function notifications(s, items, responder) {
    s.requests = [];
    s.context.fetch = async (url, options) => {
        const query = new URL(url, s.context.location.origin).searchParams;
        s.requests.push({ handler: query.get('handler'), query, options });
        if (responder) { const value = await responder(query, options); if (value) return value; }
        return { ok: true, headers: { get: () => 'application/json' }, json: async () => ({ unreadCount: 8, total: items.length, page: 1, pages: 1, items }) };
    };
    vm.runInNewContext(read('wwwroot/js/notifications.js'), s.context); await settle();
}
function item(id, extra = {}) { return { id, title: 'Update ' + id, summary: 'Short summary', category: 'leave', company: 'Example Company', createdAt: new Date(Date.now() - 120000).toISOString(), read: false, url: '/Dashboard/test/notifications?handler=Open&id=' + id, ...extra }; }

test('panels are mutually exclusive, close smoothly/inertly and restore focus on Escape', async () => {
    const s = fixture(); await s.bell.toggle.fire('click'); assert.equal(s.bell.panel.hidden, false); assert.equal(s.document.activeElement, s.bell.panel);
    await s.help.toggle.fire('click'); assert.equal(s.bell.toggle.getAttribute('aria-expanded'), 'false'); assert.equal(s.bell.panel.inert, true); assert.equal(s.help.panel.hidden, false);
    s.flushTimers(); assert.equal(s.bell.panel.hidden, true);
    let prevented = false; await s.document.fire('keydown', { key: 'Escape', preventDefault() { prevented = true; } });
    assert.equal(prevented, true); assert.equal(s.document.activeElement, s.help.toggle); assert.equal(s.help.panel.inert, true); s.flushTimers(); assert.equal(s.help.panel.hidden, true);
});
test('outside click/focus, close button, reduced motion and fast reopen do not leave stale panels', async () => {
    const s = fixture(); await s.help.toggle.fire('click'); await s.document.fire('click', { target: s.document }); s.flushTimers(); assert.equal(s.help.panel.hidden, true);
    await s.help.toggle.fire('click'); const outside = s.el('button'); outside.focus(); s.flushTimers(); assert.equal(s.help.panel.hidden, true);
    await s.help.toggle.fire('click'); await s.help.close.fire('click'); assert.equal(s.document.activeElement, s.help.toggle);
    await s.help.toggle.fire('click'); s.flushTimers(); assert.equal(s.help.panel.hidden, false); assert.equal(s.help.panel.inert, false);
    const reduced = fixture({ reduced: true }); await reduced.help.toggle.fire('click'); await reduced.help.close.fire('click');
    assert.equal(reduced.help.panel.hidden, true); assert.equal(reduced.timers.size, 0);
});
test('soft navigation updates Help from the server-rendered permission-aware content without duplicate listeners', async () => {
    const s = fixture(); assert.match(s.target.textContent, /page one/); await s.help.toggle.fire('click'); s.source.content.text = 'Help on page two';
    await s.document.fire('hrms:page-ready'); s.flushTimers(); assert.equal(s.help.panel.hidden, true); assert.match(s.target.textContent, /page two/);
    vm.runInNewContext(read('wwwroot/js/dashboard-panels.js'), s.context); assert.equal(s.help.toggle.events.click.length, 1);
});
test('bell requests and defensively renders only five compact safe linked rows with accessible read icons', async () => {
    const s = fixture(); const items = Array.from({ length: 8 }, (_, i) => item(i + 1)); items[0].title = '<img src=x onerror=alert(1)>';
    await notifications(s, items); await s.bell.toggle.fire('click'); await settle();
    const request = s.requests.find(x => x.handler === 'Inbox'); assert.equal(request.query.get('size'), '5'); assert.equal(request.query.get('read'), 'unread');
    const list = s.bell.root.querySelector('[data-notification-list]'); assert.equal(list.children.length, 5); assert.equal(list.querySelector('h3').textContent, items[0].title);
    assert.equal(list.querySelector('a').href, 'https://hrms.test/Dashboard/test/notifications?handler=Open&id=1');
    const button = list.querySelector('button'); assert.match(button.getAttribute('aria-label'), /Mark read:/); assert.equal(button.textContent, ''); assert.equal(button.querySelector('svg').getAttribute('aria-hidden'), 'true');
    assert.match(list.querySelector('time').textContent, /min ago/); assert.ok(list.querySelector('time').title);
    const before = s.requests.filter(x => x.options.method === 'POST').length; assert.equal(before, 0);
    await button.fire('click'); await settle(); const post = s.requests.find(x => x.handler === 'Read');
    assert.equal(post.options.method, 'POST'); assert.equal(post.options.headers.RequestVerificationToken, 'fixture-csrf'); assert.equal(post.options.body.get('id'), '1');
});
test('invalid/external record URLs are not made clickable, resolved tasks are quiet and failures are announced', async () => {
    const s = fixture(); await notifications(s, [item(1, { url: 'javascript:alert(1)', resolved: true }), item(2, { url: 'https://outside.test/Dashboard/x' }), item(3, { url: 'http://[' })], (q, options) => options.method === 'POST' ? { ok: false } : null);
    await s.bell.toggle.fire('click'); await settle(); const list = s.bell.root.querySelector('[data-notification-list]');
    assert.equal(list.querySelectorAll('a').length, 0); assert.equal(list.querySelector('.notification-task').textContent, 'Resolved');
    await list.querySelector('button').fire('click'); assert.match(s.bell.root.querySelector('[data-notification-status]').textContent, /Could not update/);
    assert.equal(list.querySelector('button').disabled, false);
});
test('read actions restore keyboard focus after the browser blurs a disabled icon, without stealing focus from Help', async () => {
    const s = fixture();
    await notifications(s, [item(1)], (_, options) => { if (options.method === 'POST') s.document.activeElement = s.document.body; return null; });
    await s.bell.toggle.fire('click'); await settle(); let button = s.bell.root.querySelector('[data-notification-list]').querySelector('button');
    button.focus(); await button.fire('click'); await settle();
    assert.match(s.document.activeElement.getAttribute('aria-label'), /Mark read:/);
    const pending = fixture(); let release;
    await notifications(pending, [item(1)], (_, options) => options.method === 'POST' ? new Promise(resolve => { release = resolve; }) : null);
    await pending.bell.toggle.fire('click'); await settle(); button = pending.bell.root.querySelector('[data-notification-list]').querySelector('button');
    button.focus(); const action = button.fire('click'); await pending.help.toggle.fire('click');
    release({ ok: true, headers: { get: () => 'application/json' }, json: async () => ({ ok: true }) }); await action; await settle();
    assert.equal(pending.document.activeElement, pending.help.panel);
});
test('tab switching, empty states and late failed responses cannot overwrite the latest inbox', async () => {
    const s = fixture(); let release;
    await notifications(s, [], q => q.get('handler') === 'Inbox' && q.get('read') === 'unread' ? new Promise(resolve => { release = resolve; }) : null);
    await s.bell.toggle.fire('click'); await settle(); await s.bell.root.querySelector('[data-notification-tab="all"]').fire('click'); await settle();
    release({ ok: false }); await settle(); assert.equal(s.bell.root.querySelector('[data-notification-status]').textContent, '');
    assert.match(s.bell.root.querySelector('[data-notification-list]').textContent, /caught up/);
    assert.equal(s.bell.root.querySelector('[data-notification-tab="all"]').getAttribute('aria-pressed'), 'true');
});
test('Mark all read stays disabled once the refreshed unread count reaches zero', async () => {
    const s = fixture(); let unread = 1;
    await notifications(s, [], (q) => {
        if (q.get('handler') === 'ReadAll') unread = 0;
        return { ok: true, headers: { get: () => 'application/json' }, json: async () => ({ unreadCount: unread, items: [], total: 0, page: 1, pages: 1 }) };
    });
    const button = s.bell.root.querySelector('[data-notification-read-all]'); assert.equal(button.disabled, false);
    await s.document.fire('click', { target: button }); await settle(); assert.equal(button.disabled, true);
});
test('panels have labelled dialogs, independent internal scrolling, fixed footer and responsive reduced-motion styling', () => {
    const layout = read('Pages/Shared/_DashboardLayout.cshtml'), css = read('wwwroot/css/dashboard-panels.css'), notifications = read('wwwroot/css/notifications.css');
    assert.equal((layout.match(/data-header-panel-toggle/g) || []).length, 2); assert.equal((layout.match(/role="dialog"/g) || []).length, 2);
    for (const text of ['aria-haspopup="dialog"', 'data-dashboard-help-content', 'data-header-panel-close', 'View all notifications']) assert.ok(layout.includes(text));
    for (const text of ['max-height:', 'overflow-y: auto', 'flex: 0 0 auto', 'prefers-reduced-motion', ':focus-visible', 'max-width: 600px', '--dash-blue']) assert.ok(css.includes(text));
    assert.match(notifications, /max-height: 370px/); assert.match(notifications, /-webkit-line-clamp: 1/);
    assert.doesNotMatch(read('wwwroot/js/notifications.js'), /innerHTML|insertAdjacentHTML|eval\(/);
});
