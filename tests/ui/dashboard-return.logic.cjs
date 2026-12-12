const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('./helpers/localized-vm.cjs');

const source = fs.readFileSync('wwwroot/js/dashboard-return.js', 'utf8');
const origin = 'https://hrms.test';
const list = origin + '/Dashboard/hr/employee-directory/company?Search=Engineer&PageNumber=3';
const detail = origin + '/Dashboard/hr/employee-directory/company?mode=details&id=24';
const home = origin + '/Dashboard/hr';
const context = '21:40';

function setup({ state = {}, referrer = '', departure, type = 'navigate' } = {}) {
    const events = new Map();
    const history = {
        state, traversals: [],
        replaceState(value) { this.state = value; },
        go(offset) { this.traversals.push(offset); }
    };
    const button = {
        href: home,
        dataset: { dashboardBackFallback: 'Back to dashboard' },
        getAttribute: () => 'Back to previous page',
        setAttribute() {},
        hasAttribute: () => false
    };
    const shell = {
        dataset: { navigationContext: context },
        querySelector: () => button,
        querySelectorAll: () => []
    };
    const storage = {
        getItem: () => departure ? JSON.stringify(departure) : null,
        removeItem() { departure = null; }
    };
    const window = { addEventListener() {} };
    vm.runInNewContext(source, {
        window, URL, history, location: new URL(detail), sessionStorage: storage,
        performance: { getEntriesByType: () => [{ type }] },
        document: { referrer, querySelector: () => shell, addEventListener: (type, handler) => events.set(type, handler) }
    });
    function click(link = button) {
        let prevented = false;
        events.get('click')({
            button: 0, target: { closest: () => link }, preventDefault() { prevented = true; }
        });
        return prevented;
    }
    return { button, history, click, back: window.hrmsReturn };
}

test('existing Back links reuse the previous filtered list entry', () => {
    const app = setup({ state: { hrmsReturn: { url: list, steps: 1, context } } });
    assert.equal(app.button.href, list);
    assert.equal(app.click({ href: origin + '/Dashboard/hr/employee-directory/company', hasAttribute: () => false }), true);
    assert.deepEqual(app.history.traversals, [-1]);
});

test('existing links keep their destination when another record opened the page', () => {
    const otherRecord = origin + '/Dashboard/hr/employee-directory/company?mode=details&id=19';
    const app = setup({ state: { hrmsReturn: { url: otherRecord, steps: 1, context } } });
    assert.equal(app.click({ href: list, hasAttribute: () => false }), false);
    assert.deepEqual(app.history.traversals, []);
    assert.equal(app.click(), true);
    assert.deepEqual(app.history.traversals, [-1]);
});

test('filter refinements retain the original return target and cancel restores the original entry', () => {
    const app = setup({ state: { hrmsReturn: { url: list, steps: 1, context } } });
    const refined = app.back.next(detail, true);
    assert.equal(refined.url, list);
    assert.equal(refined.steps, 2);
    app.back.activate({ hrmsReturn: refined });
    app.click();
    assert.equal(app.back.rollback(detail), true);
    assert.deepEqual(app.history.traversals, [-2, 2]);
    assert.equal(app.back.ignoreRollback(detail), true);
});

test('native navigation uses the same-tab same-company source and ignores unrelated entries', () => {
    const departure = { url: list, context, time: Date.now() };
    assert.equal(setup({ departure, referrer: list }).button.href, list);
    assert.equal(setup({ departure, referrer: list, type: 'reload' }).button.href, home);
    assert.equal(setup({ departure, referrer: home }).button.href, home);
    assert.equal(setup({ departure: { ...departure, context: '21:99' }, referrer: list }).button.href, home);
    assert.equal(setup({ departure: { ...departure, url: 'https://external.test/Dashboard/hr' }, referrer: 'https://external.test/Dashboard/hr' }).button.href, home);
});
