const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('./helpers/localized-vm.cjs');
const read = p => fs.readFileSync(path.join(__dirname, '../..', p), 'utf8');
class Element {
    constructor() { this.events = {}; this.style = {}; this.dataset = {}; this.value = '1'; this.isConnected = true; this.clientWidth = 600; this.clientHeight = 500; }
    addEventListener(name, fn) { (this.events[name] ??= []).push(fn); }
    async fire(name, data = {}) { for (const fn of this.events[name] ?? []) await fn({ preventDefault() {}, stopPropagation() {}, ...data }); }
    focus() { this.focused = true; } showModal() { this.open = true; } close() { this.open = false; this.fire('close'); }
    removeAttribute(name) { delete this[name]; } getClientRects() { return this.visible === false ? [] : [1]; }
}
function fixture(source = '/ProfileImages/' + 'a'.repeat(32)) {
    const nodes = Object.fromEntries(['image','stage','zoom','fit','status','title','scale','close'].map(k => [k, new Element()]));
    nodes.image.naturalWidth = 512; nodes.image.naturalHeight = 512;
    const dialog = new Element(); dialog.querySelector = s => nodes[s.slice(12, -1)]; dialog.querySelectorAll = () => [nodes.close];
    const document = new Element(), window = new Element(), thumbnail = { src: source };
    const trigger = new Element(), summary = new Element(); trigger.dataset.photoName = '<Friendly Person>'; trigger.querySelector = () => thumbnail; trigger.closest = () => ({ querySelector: () => summary });
    document.querySelector = () => dialog;
    const ctx = { document, window, URL, location: { origin: 'https://hrms.test' } };
    vm.runInNewContext(read('wwwroot/js/profile-photo-viewer.js'), ctx);
    const open = async () => document.fire('click', { target: { closest: () => trigger } });
    return { ctx, nodes, dialog, trigger, thumbnail, summary, open };
}
test('opens an unmodified authorized image URL with safe text and waits for image load before zooming', async () => {
    const s = fixture(); await s.open(); assert.equal(s.dialog.open, true); assert.equal(s.nodes.close.focused, true); assert.match(s.nodes.image.src, /^https:\/\/hrms.test\/ProfileImages\//);
    assert.equal(s.nodes.title.textContent, '<Friendly Person>'); assert.equal(s.nodes.zoom.disabled, true);
    s.nodes.image.onload(); assert.equal(s.nodes.image.hidden, false); assert.equal(s.nodes.zoom.disabled, false); assert.equal(s.nodes.image.style.width, '468px');
});
test('zoom grows the image and Fit resets to the viewport while retaining uncropped pixels', async () => {
    const s = fixture(); await s.open(); s.nodes.image.onload(); s.nodes.zoom.value = '2'; await s.nodes.zoom.fire('input');
    assert.equal(s.nodes.image.style.width, '936px'); assert.equal(s.nodes.scale.value, '200%'); await s.nodes.fit.fire('click'); assert.equal(s.nodes.zoom.value, '1'); assert.equal(s.nodes.image.style.width, '468px');
});
test('close removes the private image URL and restores focus, including a collapsed profile menu', async () => {
    const s = fixture(); await s.open(); await s.nodes.close.fire('click'); assert.equal(s.dialog.open, false); assert.equal(s.nodes.image.src, undefined); assert.equal(s.trigger.focused, true);
    await s.open(); s.trigger.visible = false; await s.nodes.close.fire('click'); assert.equal(s.summary.focused, true);
});
test('revoked or missing images show an error and never enable zoom; navigation closes stale private previews', async () => {
    const s = fixture(); await s.open(); s.nodes.image.onerror(); assert.match(s.nodes.status.textContent, /access has changed/); assert.equal(s.nodes.zoom.disabled, true);
    await s.ctx.document.fire('hrms:page-ready'); assert.equal(s.dialog.open, false); assert.equal(s.nodes.image.src, undefined);
});
test('single delegated binding handles refreshed thumbnails and does not duplicate on soft navigation', async () => {
    const s = fixture(); vm.runInNewContext(read('wwwroot/js/profile-photo-viewer.js'), s.ctx); assert.equal(s.ctx.document.events.click.length, 1);
    s.thumbnail.src = '/ProfileImages/' + 'b'.repeat(32); await s.open(); assert.ok(s.nodes.image.src.endsWith('b'.repeat(32)));
});
test('unsafe URLs, unrelated endpoints and initials-only buttons do not open the viewer', async () => {
    for (const url of ['javascript:alert(1)', 'data:image/png;base64,abc', '/Dashboard/hr-manager/secret', 'https://name:password@outside.test/photo.png']) {
        const s = fixture(url); await s.open(); assert.notEqual(s.dialog.open, true);
    }
    const s = fixture(); s.trigger.disabled = true; await s.open(); assert.notEqual(s.dialog.open, true);
});
test('shared viewer and display-name UI preserve accessibility, identity separation and mobile/reduced-motion styles', () => {
    const viewer = read('Pages/Shared/_ProfilePhotoViewer.cshtml'), photo = read('Pages/Shared/_ProfilePhoto.cshtml'), profile = read('Pages/Dashboard/ProfileSettings.cshtml'), css = read('wwwroot/css/picture-editor.css');
    assert.match(viewer, /<dialog/); assert.match(viewer, /aria-labelledby/); assert.match(viewer, /type="range"/); assert.match(photo, /aria-haspopup="dialog"/); assert.match(photo, /SafeSource/);
    assert.match(profile, /official employee record/); assert.match(profile, /asp-page-handler="ChangeDisplayName"/); assert.match(profile, /name="expectedName"/); assert.match(profile, /autocomplete="nickname"/);
    assert.match(css, /\.profile-photo-stage.*overflow: auto/); assert.match(css, /prefers-reduced-motion/); assert.match(css, /max-width: 520px/);
});
