const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('./helpers/localized-vm.cjs');
const read = file => fs.readFileSync(path.join(__dirname, '../..', file), 'utf8');
function setup({ complete = false, width = 0 } = {}) {
    const classes = new Set(), events = {}, initials = { hidden: false };
    const mark = { querySelector: () => initials, classList: { toggle: (name, on) => on ? classes.add(name) : classes.delete(name), remove: name => classes.delete(name) } };
    const image = { dataset: {}, hidden: true, complete, naturalWidth: width, closest: () => mark, addEventListener: (event, fn) => events[event] = fn };
    const context = { document: { querySelectorAll: () => [image] } };
    vm.runInNewContext(read('wwwroot/js/company-choice.js'), context);
    return { image, initials, classes, events, context };
}
test('saved pictures replace initials only after successful loading and fit without cropping', () => {
    const s = setup(); assert.equal(s.initials.hidden, false); assert.equal(s.image.hidden, true);
    s.image.naturalWidth = 240; s.events.load(); assert.equal(s.image.hidden, false); assert.equal(s.initials.hidden, true); assert.equal(s.classes.has('has-image'), true);
    assert.match(read('wwwroot/css/auth.css'), /object-fit: contain/);
});
test('broken and cached image states retain readable initials; binding does not duplicate', () => {
    for (const complete of [false, true]) {
        const s = setup({ complete, width: complete ? 200 : 0 }); s.events.error();
        assert.equal(s.image.hidden, true); assert.equal(s.initials.hidden, false); assert.equal(s.classes.has('has-image'), false);
        const previous = s.events.load; vm.runInNewContext(read('wwwroot/js/company-choice.js'), s.context); assert.equal(previous, s.events.load);
    }
    const cached = setup({ complete: true, width: 100 }); assert.equal(cached.image.hidden, false); assert.equal(cached.initials.hidden, true);
});
test('chooser uses saved per-company pictures, decorative images, safe fallback and unchanged switch forms', () => {
    const view = read('Pages/ChooseCompany.cshtml');
    for (const value of ['company.DisplayLogoUrl', 'data-company-initials', 'alt=""', 'referrerpolicy="no-referrer"', 'asp-page-handler="Switch"', 'name="companyId" value="@company.Id"']) assert.ok(view.includes(value));
    assert.doesNotMatch(view, /onerror=|Html.Raw/);
    const css = read('wwwroot/css/auth.css'); assert.match(css, /--button-start: var\(--auth-button-start\)/); assert.match(css, /\.company-choice-mark \[hidden\]/);
});
test('rounded chooser card has a clean edge without the overlapping top accent strip', () => {
    const css = read('wwwroot/css/auth.css');
    assert.doesNotMatch(css, /\.company-choice-card::before\s*\{/);
    assert.match(css, /\.company-choice-card\s*\{[^}]*border-radius: 28px/s);
    assert.match(css, /\.company-choice-card\s*\{[^}]*overflow: hidden/s);
});
test('larger logo tiles share their responsive size with the card grid and retain uncropped images', () => {
    const css = read('wwwroot/css/auth.css'), mobile = css.slice(css.indexOf('@media (max-width: 780px)'));
    assert.match(css, /\.company-choice-page\s*\{[^}]*--company-logo-size: 80px/s);
    assert.match(mobile, /\.company-choice-page\s*\{[^}]*--company-logo-size: 64px/s);
    assert.match(css, /grid-template-columns: var\(--company-logo-size\) minmax\(0, 1fr\) auto/);
    assert.match(css, /\.company-choice-mark\s*\{[^}]*width: var\(--company-logo-size\);[^}]*height: var\(--company-logo-size\)/s);
    assert.match(css, /\.company-choice-mark img\s*\{[^}]*padding: 3px;[^}]*object-fit: contain/s);
    assert.match(css, /\.company-choice-option\s*\{[^}]*min-height: 144px/s);
    assert.match(mobile, /\.company-choice-option\s*\{[^}]*min-height: 124px/s);
    assert.match(read('Pages/ChooseCompany.cshtml'), /width="80" height="80"/);
});
