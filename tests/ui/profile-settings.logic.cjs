const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('./helpers/localized-vm.cjs');
const read = p => fs.readFileSync(path.join(__dirname, '../..', p), 'utf8');
class Element {
    constructor() { this.events = {}; this.dataset = {}; this.isConnected = true; }
    addEventListener(type, fn) { (this.events[type] ??= []).push(fn); }
    fire(type, details = {}) { const event = { prevented: false, preventDefault() { this.prevented = true; }, ...details }; for (const fn of this.events[type] ?? []) fn(event); return event; }
}
function fixture() {
    const name = { name: 'displayName', value: 'Original Name', defaultValue: 'Original Name' };
    const password = { name: 'newPassword', value: '', defaultValue: '' };
    const nameForm = new Element(), passwordForm = new Element(), root = new Element();
    nameForm.dataset.initialName = 'Original Name'; nameForm.querySelectorAll = () => [name]; passwordForm.querySelectorAll = () => [password]; root.querySelectorAll = () => [nameForm, passwordForm];
    const document = new Element(), window = new Element(); document.querySelector = () => root; const prompts = []; let answer = false;
    window.confirm = text => { prompts.push(text); return answer; };
    const ctx = { document, window }; vm.runInNewContext(read('wwwroot/js/profile-settings.js'), ctx);
    return { ctx, root, nameForm, passwordForm, name, password, prompts, answer: value => answer = value };
}
test('clean settings do not warn; edited or restored name drives native unload and dashboard navigation protection', () => {
    const s = fixture(); assert.equal(s.ctx.window.fire('beforeunload').prevented, false);
    s.name.value = 'Unsaved Name'; const event = s.ctx.window.fire('beforeunload'); assert.equal(event.prevented, true); assert.equal(event.returnValue, '');
    assert.equal(s.ctx.document.fire('hrms:before-navigate').prevented, true); s.answer(true); assert.equal(s.ctx.document.fire('hrms:before-navigate').prevented, false);
    s.name.value = 'Original Name'; assert.equal(s.ctx.window.fire('beforeunload').prevented, false);
});
test('a save ignores only its submitted section and warns before discarding another edited section', () => {
    const s = fixture(); s.name.value = 'New Name'; assert.equal(s.nameForm.fire('submit').prevented, false); assert.equal(s.ctx.window.fire('beforeunload').prevented, false);
    s.nameForm.fire('input'); s.password.value = 'Fictional-unsaved!123'; assert.equal(s.nameForm.fire('submit').prevented, true); assert.equal(s.ctx.window.fire('beforeunload').prevented, true);
    s.answer(true); assert.equal(s.nameForm.fire('submit').prevented, false); assert.equal(s.ctx.window.fire('beforeunload').prevented, false);
});
test('password edits and rejected server name drafts are treated as unsaved without storing secrets', () => {
    const s = fixture(); s.password.value = 'Fictional-unsaved!123'; assert.equal(s.ctx.window.fire('beforeunload').prevented, true);
    s.password.value = ''; s.name.value = 'Rejected draft'; assert.equal(s.ctx.window.fire('beforeunload').prevented, true);
    assert.doesNotMatch(read('wwwroot/js/profile-settings.js'), /localStorage|sessionStorage|console\.|JSON\.stringify/);
});
test('soft navigation and script reload do not duplicate handlers or keep a detached form dirty', () => {
    const s = fixture(); s.name.value = 'Unsaved'; vm.runInNewContext(read('wwwroot/js/profile-settings.js'), s.ctx); s.ctx.document.fire('hrms:page-ready'); assert.equal(s.nameForm.events.submit.length, 1);
    s.root.isConnected = false; assert.equal(s.ctx.window.fire('beforeunload').prevented, false); s.ctx.document.querySelector = () => null; s.ctx.document.fire('hrms:page-ready'); assert.equal(s.ctx.window.fire('beforeunload').prevented, false);
});
test('My Profile is an overview with a labelled pencil; settings keeps independent self-service forms and bottom return navigation', () => {
    const overview = read('Pages/Dashboard/MyProfile.cshtml'), settings = read('Pages/Dashboard/ProfileSettings.cshtml'), menu = read('Pages/Shared/_DashboardProfileDropdown.cshtml');
    const hero = read('Pages/Dashboard/_MyProfileHero.cshtml');
    assert.match(overview, /PartialAsync\("_MyProfileHero", Model\)/);
    assert.match(hero, /Edit profile/); assert.match(hero, /asp-page="\/Dashboard\/ProfileSettings"/);
    assert.doesNotMatch(overview + hero, /Save display name|name="displayName"/);
    assert.match(hero, /_ProfilePhoto/); assert.doesNotMatch(hero, /_PictureEditor/);
    assert.match(settings, /Profile pictures are managed by HR/); assert.doesNotMatch(settings, /_PictureEditor/); assert.match(settings, /data-settings-save="name"/); assert.match(settings, /data-settings-save="password"/); assert.match(settings, /profile-settings-bottom/); assert.match(menu, /asp-page="\/Dashboard\/ProfileSettings"/); assert.match(menu, />@L\["Settings"\]<\/span>/);
    for (const name of ['currentPassword', 'newPassword', 'confirmPassword']) assert.match(settings, new RegExp('type="password" name="' + name + '"'));
    assert.doesNotMatch(settings, /asp-for=".*Password"|value="@.*Password|name="userId"|name="employeeId"/);
});
test('navigation supports canceling before a fetch and restores the address after canceled browser Back', () => {
    const source = read('wwwroot/js/dashboard.js'); assert.match(source, /hrms:before-navigate.*cancelable: true/); assert.match(source, /historyMode === "pop".*renderedNavigationUrl/);
    assert.ok(source.indexOf('hrms:before-navigate') < source.indexOf('const sequence = ++navigationSequence'));
});
test('settings layout uses theme tokens, responsive password fields and visible keyboard focus', () => {
    const css = read('wwwroot/css/profile-settings.css'); assert.match(css, /var\(--dash-border\)/); assert.match(css, /max-width: 800px/); assert.match(css, /grid-template-columns: 1fr/); assert.match(css, /focus-visible/);
});
