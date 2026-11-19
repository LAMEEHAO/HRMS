const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('./helpers/localized-vm.cjs');
const root = path.resolve(__dirname, '../..');
const source = fs.readFileSync(path.join(root, 'wwwroot/js/recruitment-public-validation.js'), 'utf8');
class Element {
    constructor({ name = '', type = '', id = '', dataset = {} } = {}) {
        Object.assign(this, { name, type, id, dataset }); this.attributes = new Map(); this.classes = new Set(); this.events = new Map();
        this.classList = { add: c => this.classes.add(c) };
    }
    setAttribute(k, v) { this.attributes.set(k, v); }
    getAttribute(k) { return this.attributes.get(k); }
    closest() { return this.section || null; }
    addEventListener(k, fn) { this.events.set(k, fn); }
    focus(options) { this.focusOptions = options; }
    scrollIntoView(options) { this.scrollOptions = options; }
    insertAdjacentElement(position, element) { this.inserted = { position, element }; }
}
function fixture({ name = 'Input.FullName', type = 'text', grouped = false, existing = true, reduced = false } = {}) {
    const control = new Element({ name, type, id: 'test-field' }), section = new Element({ id: 'contact' });
    control.section = section;
    const hidden = new Element({ name, type: 'hidden' }), nav = new Element();
    const key = grouped ? 'Input.EmergencyContacts' : name;
    const link = new Element({ dataset: { validationField: key, validationMessage: 'Complete this field.' } });
    const message = new Element({ dataset: { valmsgFor: key } });
    const summary = { querySelectorAll: () => [link] };
    const messages = existing ? [message] : [];
    const document = {
        querySelector: selector => selector === '[data-recruitment-error-summary]' ? summary : nav,
        querySelectorAll: selector => selector === '[data-valmsg-for]' ? messages : [hidden, control],
        createElement: () => new Element()
    };
    vm.runInNewContext(source, { document, window: { matchMedia: () => ({ matches: reduced }) } });
    return { control, hidden, section, nav, link, message, messages };
}
test('server errors highlight the visible field, section and navigation; hidden checkbox values are ignored', () => {
    const h = fixture({ name: 'Input.DataConsent', type: 'checkbox' });
    assert.ok(h.control.classes.has('input-validation-error'));
    assert.equal(h.control.attributes.get('aria-invalid'), 'true');
    assert.equal(h.hidden.attributes.get('aria-invalid'), undefined);
    assert.ok(h.section.classes.has('candidate-section-invalid')); assert.ok(h.nav.classes.has('candidate-nav-invalid'));
    assert.ok(h.control.attributes.get('aria-describedby').includes(h.message.id));
    assert.equal(h.control.focusOptions.preventScroll, true); assert.equal(h.control.scrollOptions.block, 'center');
});
test('clicking the summary focuses the field, honoring reduced-motion preferences', () => {
    const h = fixture({ reduced: true }); let prevented = false;
    h.link.events.get('click')({ preventDefault() { prevented = true; } });
    assert.ok(prevented); assert.equal(h.control.scrollOptions.behavior, 'auto');
});
test('missing emergency contacts highlight the first name input and attach the section error', () => {
    const h = fixture({ name: 'Input.EmergencyContacts[0].ContactName', grouped: true });
    assert.equal(h.control.attributes.get('aria-invalid'), 'true'); assert.ok(h.message.classes.has('field-validation-error'));
});
test('fields without an existing error span get safely-created inline feedback', () => {
    const h = fixture({ name: 'Cv', type: 'file', existing: false });
    const message = h.section.inserted.element;
    assert.equal(message.textContent, 'Complete this field.'); assert.ok(message.classes.has('field-validation-error'));
});
test('public forms supply inline messages for every non-hidden text/number/date/dropdown field', () => {
    for (const page of ['Apply', 'Candidate']) {
        const markup = fs.readFileSync(path.join(root, `Pages/Recruitment/${page}.cshtml`), 'utf8');
        for (const match of markup.matchAll(/<(input|select|textarea)\b[^>]*asp-for="([^"]+)"[^>]*>/g)) {
            if (/type="hidden"/.test(match[0]) || /IsPrimary/.test(match[2])) continue;
            assert.ok(markup.includes(`asp-validation-for="${match[2]}"`), `${page}: missing feedback for ${match[2]}`);
        }
        assert.ok(markup.includes('_RecruitmentPublicValidation')); assert.ok(markup.includes('recruitment-public-validation.js'));
    }
});
test('error styles cover input, textarea, select, checkbox and section navigation', () => {
    const css = fs.readFileSync(path.join(root, 'wwwroot/css/recruitment-public.css'), 'utf8');
    for (const selector of ['input.input-validation-error', 'select.input-validation-error', 'textarea.input-validation-error', 'input[type="checkbox"].input-validation-error', '.candidate-nav-invalid']) assert.ok(css.includes(selector));
    assert.match(css, /border-color: #c23d3d/); assert.match(css, /background: #fff6f5/);
});
test('legacy questionnaire remains isolated and the current fill-up uses the full synced form', () => {
    const markup = fs.readFileSync(path.join(root, 'Pages/Shared/_PreInterviewQuestionnaire.cshtml'), 'utf8');
    const properties = [...markup.matchAll(/<(input|select|textarea)\b[^>]*asp-for="([^"]+)"[^>]*>/g)].map(match => match[2]);
    assert.equal(properties.length, 12);
    assert.ok(properties.every(property => property.startsWith('Input.PreInterview.')));
    for (const property of properties) assert.ok(markup.includes(`asp-validation-for="${property}"`));
    for (const duplicate of ['Input.FullName', 'Input.PersonalEmail', 'Input.MobileNo', 'Input.Education', 'Input.Employment', 'Input.References', 'Cv', 'Input.ExpectedSalary', 'Input.NoticePeriodDays']) assert.ok(!properties.some(property => property.startsWith(duplicate)));
    const page = fs.readFileSync(path.join(root, 'Pages/Recruitment/Candidate.cshtml'), 'utf8');
    assert.match(page, /else if \(isFillUp\)[\s\S]*?_EmployeeFillUpForm/);
    assert.match(page, /var isBackgroundForm = isApplication;/);
});
