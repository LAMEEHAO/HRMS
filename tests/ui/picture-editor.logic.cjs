const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('./helpers/localized-vm.cjs');
const read = p => fs.readFileSync(path.join(__dirname, '../..', p), 'utf8');
class Element {
    constructor() { this.events = {}; this.value = ''; this.dataset = {}; this.disabled = false; this.isConnected = true; this.children = []; this.classList = { add() {}, remove() {} }; this.calls = []; }
    addEventListener(name, fn) { (this.events[name] ??= []).push(fn); }
    async fire(name, args = {}) { for (const fn of this.events[name] ?? []) await fn({ preventDefault() {}, stopPropagation() {}, ...args }); }
    getContext() { return Object.fromEntries(['clearRect', 'save', 'translate', 'rotate', 'scale', 'drawImage', 'restore'].map(name => [name, (...args) => this.calls.push({ name, args })])); }
    focus() { this.focused = true; }
    showModal() { this.open = true; }
    close() { this.open = false; this.fire('close'); }
    replaceChildren(...children) { this.children = children; }
    setPointerCapture() {}
    getBoundingClientRect() { return { width: 512, height: 512 }; }
}
function fixture(company = false) {
    const nodes = Object.fromEntries(['form','canvas','preview','file','zoom','pan-x','pan-y','rotation','status','save','open','cancel','rotate','reset','placeholder','feedback', ...(company ? ['fit','wide'] : [])].map(k => [k, new Element()]));
    nodes.zoom.value = '1'; nodes['pan-x'].value = nodes['pan-y'].value = nodes.rotation.value = '0'; if (company) { nodes.fit.checked = true; nodes.wide.value = 'false'; }
    const dialog = new Element(), version = new Element(), logo = new Element(), companyVersion = new Element(); version.value = 'initial-version';
    nodes.form.action = '/Dashboard/hr-manager/pictures/' + (company ? 'company/1' : 'employee/1'); nodes.form.querySelector = () => version;
    const root = new Element(); root.dataset = { pictureKind: company ? 'company' : 'employee', pictureId: '1' };
    root.querySelector = selector => selector === 'dialog' ? dialog : nodes[selector.slice(14, -1)];
    root.querySelectorAll = selector => selector === 'button' ? ['open','cancel','save','rotate','reset'].map(k => nodes[k]) : [nodes.cancel];
    const document = new Element(), avatar = new Element(); document.querySelectorAll = selector => selector === '[data-picture-editor]' ? [root] : [avatar];
    document.querySelector = () => ({ querySelector: s => s.includes('LogoUrl') ? logo : companyVersion }); document.createElement = () => new Element();
    const window = new Element(), revoked = [], images = [], requests = [];
    const ctx = { document, window, URL: { createObjectURL: () => 'blob:fixture', revokeObjectURL: x => revoked.push(x) }, Image: class { constructor() { images.push(this); this.naturalWidth = 400; this.naturalHeight = 200; } }, FormData: class { constructor() { this.version = version.value; this.zoom = nodes.zoom.value; this.fileEnabled = !nodes.file.disabled; this.csrf = 'fixture-token'; } }, fetch: async (url, opts) => { requests.push({ url, opts }); return { ok: true, headers: { get: () => 'application/json' }, json: async () => ({ url: '/ProfileImages/' + 'a'.repeat(32), version: 'new-version' }) }; } };
    vm.runInNewContext(read('wwwroot/js/picture-editor.js'), ctx);
    async function load(selected = { name: 'photo.png', size: 2000 }) { nodes.file.files = [selected]; await nodes.file.fire('change'); images.at(-1)?.onload(); }
    return { ctx, nodes, dialog, root, avatar, version, logo, companyVersion, revoked, requests, images, load };
}
test('editor attaches once across soft-navigation and script reloads', async () => {
    const s = fixture(); vm.runInNewContext(read('wwwroot/js/picture-editor.js'), s.ctx); await s.ctx.document.fire('hrms:page-ready');
    assert.equal(s.nodes.open.events.click.length, 1); assert.equal(s.nodes.open.disabled, false);
});
test('choose image, zoom, pan, rotate and reset update the real canvas geometry', async () => {
    const s = fixture(); await s.nodes.open.fire('click'); assert.equal(s.dialog.open, true); assert.equal(s.nodes.file.focused, true); await s.load();
    assert.equal(s.nodes.save.disabled, false); s.nodes.zoom.value = '2'; s.nodes['pan-x'].value = '1'; await s.nodes.zoom.fire('input');
    assert.ok(s.nodes.canvas.calls.some(x => x.name === 'translate' && x.args[0] > 256));
    await s.nodes.rotate.fire('click'); assert.equal(s.nodes.rotation.value, '90'); assert.equal(s.nodes['pan-x'].value, '0');
    await s.nodes.reset.fire('click'); assert.equal(s.nodes.zoom.value, '1'); assert.equal(s.nodes.rotation.value, '0');
    await s.nodes.canvas.fire('pointerdown', { clientX: 200, clientY: 100, pointerId: 1 }); await s.nodes.canvas.fire('pointermove', { clientX: 10000, clientY: 100 }); assert.equal(s.nodes['pan-x'].value, '1');
});
test('horizontal and vertical position sliders and canvas drag work on square images at zoom 1', async () => {
    const s = fixture();
    s.ctx.Image = class { constructor() { s.images.push(this); this.naturalWidth = 512; this.naturalHeight = 512; } };
    await s.load();
    s.nodes.canvas.calls.length = 0;
    s.nodes['pan-x'].value = '0.5'; s.nodes['pan-y'].value = '-0.5';
    await s.nodes['pan-x'].fire('input');
    const translate = s.nodes.canvas.calls.findLast(x => x.name === 'translate');
    assert.deepEqual(translate.args, [256 + 64, 256 - 64]);
    await s.nodes.canvas.fire('pointerdown', { clientX: 256, clientY: 256, pointerId: 1 });
    await s.nodes.canvas.fire('pointermove', { clientX: 192, clientY: 320 });
    assert.equal(Number(s.nodes['pan-x'].value), 0);
    assert.equal(Number(s.nodes['pan-y'].value), 0);
});
test('cancel revokes temporary image and preserves old server picture without a request', async () => {
    const s = fixture(); await s.nodes.open.fire('click'); await s.load(); await s.nodes.cancel.fire('click');
    assert.equal(s.dialog.open, false); assert.deepEqual(s.revoked, ['blob:fixture']); assert.equal(s.requests.length, 0); assert.equal(s.avatar.children.length, 0); assert.equal(s.nodes.open.focused, true);
});
test('invalid or oversized client files keep saving disabled', async () => {
    for (const selected of [{ name: 'evil.svg', size: 100 }, { name: 'huge.png', size: 6000000 }, { name: 'empty.jpg', size: 0 }]) {
        const s = fixture(); await s.load(selected); assert.equal(s.nodes.save.disabled, true); assert.match(s.nodes.status.textContent, /Choose/); assert.equal(s.requests.length, 0);
    }
});
test('submit sends multipart original with version and updates company picture/form version only after success', async () => {
    const s = fixture(true); await s.load(); s.nodes.wide.value = 'true'; await s.nodes.wide.fire('input'); assert.equal(s.nodes.canvas.height, 256); assert.equal(s.nodes.preview.width, 160);
    await s.nodes.form.fire('submit'); assert.equal(s.requests.length, 1); assert.equal(s.requests[0].opts.body.fileEnabled, true); assert.equal(s.requests[0].opts.credentials, 'same-origin');
    assert.equal(s.logo.value, '/ProfileImages/' + 'a'.repeat(32)); assert.equal(s.companyVersion.value, 'new-version'); assert.equal(s.version.value, 'new-version'); assert.equal(s.avatar.children.length, 1);
});
test('server errors and sign-in redirects do not replace old picture or stale form values', async () => {
    for (const response of [{ ok: false, headers: { get: () => 'application/json' }, json: async () => ({ error: 'Permission revoked' }) }, { redirected: true }]) {
        const s = fixture(true); await s.load(); s.ctx.fetch = async () => response; await s.nodes.form.fire('submit'); assert.equal(s.avatar.children.length, 0); assert.equal(s.version.value, 'initial-version'); assert.equal(s.nodes.save.disabled, false); assert.ok(s.nodes.status.textContent.length);
    }
});
test('saving disables duplicate submission, crop changes and Escape until the response', async () => {
    const s = fixture(); await s.load(); let finish; s.ctx.fetch = () => new Promise(resolve => finish = resolve); const pending = s.nodes.form.fire('submit');
    assert.equal(s.nodes.file.disabled, true); let prevented = false; await s.dialog.fire('cancel', { preventDefault() { prevented = true; } }); assert.equal(prevented, true); await s.nodes.form.fire('submit');
    finish({ ok: false, headers: { get: () => 'application/json' }, json: async () => ({ error: 'Failed' }) }); await pending; assert.equal(s.nodes.file.disabled, false);
});
test('markup keeps labels, CSRF form, keyboard alternatives and mobile/reduced-motion layout', () => {
    const view = read('Pages/Shared/_PictureEditor.cshtml'), css = read('wwwroot/css/picture-editor.css');
    const newPhoto = read('Pages/Shared/_NewEmployeePhotoField.cshtml');
    assert.match(view, /asp-page="\/Dashboard\/Picture"/); assert.match(view, /enctype="multipart\/form-data"/); assert.match(view, /aria-labelledby/); assert.match(view, /Horizontal position/); assert.match(view, /Fit entire logo/);
    assert.match(newPhoto, /data-new-photo-editor/); assert.match(newPhoto, /name="ProfilePhoto"/); assert.match(newPhoto, /name="PhotoRotation"/); assert.match(newPhoto, /name="PhotoZoom"/);
    assert.match(css, /max-height: calc\(100dvh/); assert.match(css, /overflow-y: auto/); assert.match(css, /prefers-reduced-motion/); assert.match(css, /max-width: 620px/);
});
