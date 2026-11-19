// No browser, database, SMTP or additional packages are required for these logic checks.
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('./helpers/localized-vm.cjs');
const root = path.resolve(__dirname, '../..');
const script = fs.readFileSync(path.join(root, 'wwwroot/js/recruitment-workflow.js'), 'utf8');
const css = fs.readFileSync(path.join(root, 'wwwroot/css/recruitment-workflow.css'), 'utf8');

class Element {
    constructor(rect = {}) {
        this.rect = rect; this.dataset = {}; this.isConnected = true; this.children = []; this.events = new Map();
        const classes = new Set();
        this.classList = { add: (...v) => v.forEach(x => classes.add(x)), remove: (...v) => v.forEach(x => classes.delete(x)), contains: v => classes.has(v) };
        this.values = new Map(); this.style = { setProperty: (k, v) => this.values.set(k, v), removeProperty: k => this.values.delete(k) };
    }
    getBoundingClientRect() { return this.rect; }
    setAttribute() { }
    appendChild(child) { child.parent = this; this.children.push(child); }
    remove() { this.isConnected = false; this.parent.children = this.parent.children.filter(x => x !== this); }
    addEventListener(name, fn) { this.events.set(name, fn); }
    removeEventListener(name) { this.events.delete(name); }
    emit(name) { this.events.get(name)?.(); }
}
class Form { matches() { return true; } }
function fixture({ reduced = false, validation = '', fonts = Promise.resolve() } = {}) {
    const progress = new Element(), list = new Element({ left: 20, top: 10, width: 1100 }), scroll = new Element({ left: 20, right: 1200 });
    const markers = Array.from({ length: 5 }, (_, n) => new Element({ left: 50 + n * 170, top: 29.5, width: 27.5, height: 27.5 }));
    const lines = Array.from({ length: 4 }, (_, n) => new Element({ left: 120 + n * 170, top: 41, width: 60, height: 3 }));
    const steps = markers.map((marker, index) => {
        const step = new Element({ left: 50, right: 1100 });
        step.querySelector = selector => selector === '.recruitment-flow-marker' ? marker : selector === '.recruitment-flow-line' ? lines[index] : null;
        return step;
    });
    const lookup = selector => steps[Number(selector.match(/data-progress-step="(\d+)"/)?.[1])];
    list.querySelector = lookup;
    progress.querySelector = selector => selector === '.recruitment-flow-list' ? list : selector === '.recruitment-flow-scroll' ? scroll : lookup(selector);
    progress.dataset = { progressActive: '0', progressComplete: '0' };
    let observer; let nextTimer = 0; const timers = new Map(), events = new Map();
    const window = { matchMedia: () => ({ matches: reduced }), setTimeout: (fn, delay) => { timers.set(++nextTimer, { fn, delay }); return nextTimer; }, clearTimeout: id => timers.delete(id) };
    const document = {
        fonts: { ready: fonts },
        querySelector: selector => selector === '[data-requisition-progress]' ? progress : { textContent: validation },
        createElement: () => new Element(), addEventListener: (name, fn) => events.set(name, fn)
    };
    vm.runInNewContext(script, { window, document, HTMLFormElement: Form,
        requestAnimationFrame: fn => queueMicrotask(fn), ResizeObserver: class { constructor(fn) { observer = fn; } observe() { } disconnect() { observer = null; } } });
    const flush = () => new Promise(resolve => setImmediate(resolve));
    return {
        progress, list, markers, steps, lines, window, timers, flush,
        runner: () => list.children[0],
        async submit(active, complete = active) {
            events.get('submit')({ target: new Form(), submitter: { value: 'approve' } });
            progress.dataset.progressActive = String(active); progress.dataset.progressComplete = String(complete);
            lines.forEach((line, index) => { if (index < active) line.classList.add('is-complete'); else line.classList.remove('is-complete'); });
            window.__hrmsRequisitionProgress.prepareConnections();
            events.get('hrms:page-ready')(); await flush();
        },
        finishCelebration() { for (const [id, t] of timers) if (t.delay === 850) { timers.delete(id); t.fn(); } },
        resize(width) { list.rect.width = width; observer?.(); }
    };
}
test('the runner uses the tick circle centre and circle diameter, not the pill midpoint', async () => {
    const h = fixture(); await h.submit(4); const runner = h.runner();
    assert.equal(runner.values.get('--runner-end-x'), '723.75px');
    assert.equal(runner.values.get('--runner-end-y'), '33.25px');
    assert.equal(runner.values.get('--runner-size'), '27.50px');
    assert.equal(runner.values.get('--runner-start-x'), '43.75px');
});
test('arrival removes the runner and clears the arrival state without another slide', async () => {
    const h = fixture(); await h.submit(4); h.runner().emit('animationend');
    assert.equal(h.runner(), undefined); assert.ok(h.steps[4].classList.contains('is-celebrating'));
    h.finishCelebration(); assert.equal(h.progress.classList.contains('is-advancing'), false); assert.equal(h.timers.size, 0);
});
test('repeat submissions remove old runners and their animation callbacks', async () => {
    const h = fixture(); await h.submit(2); const old = h.runner(); await h.submit(3);
    assert.equal(old.isConnected, false); assert.equal(h.list.children.length, 1);
    old.emit('animationend'); assert.equal(h.list.children.length, 1);
    assert.equal(h.runner().values.get('--runner-end-x'), '553.75px');
});
test('a font-loading race cannot start an animation from an outdated submission', async () => {
    let ready; const h = fixture({ fonts: new Promise(resolve => { ready = resolve; }) });
    await h.submit(2); await h.submit(4); ready(); await h.flush();
    assert.equal(h.list.children.length, 1); assert.equal(h.runner().values.get('--runner-end-x'), '723.75px');
    assert.ok(h.progress.classList.contains('is-advancing'));
});
test('a width change finishes safely instead of using an old endpoint', async () => {
    const h = fixture(); await h.submit(4); h.resize(900);
    assert.equal(h.runner(), undefined); h.finishCelebration(); assert.equal(h.timers.size, 0);
});
test('validation errors and reduced motion skip the sliding animation', async () => {
    for (const settings of [{ reduced: true }, { validation: 'Fix this field' }]) {
        const h = fixture(settings); await h.submit(2);
        assert.equal(h.runner(), undefined); assert.equal(h.progress.classList.contains('is-advancing'), false);
    }
});
test('all approval destinations use their actual circle position', async () => {
    const h = fixture();
    for (const [index, expected] of [[2, '383.75px'], [3, '553.75px'], [4, '723.75px']]) {
        await h.submit(index); assert.equal(h.runner().values.get('--runner-end-x'), expected);
        h.runner().emit('animationend'); h.finishCelebration();
    }
});
test('green connectors share the circle trajectory and clock, clipping the fill to each gap', async () => {
    const h = fixture(); await h.submit(2, 1);
    const runner = h.runner(), first = h.lines[0], second = h.lines[1];
    for (const line of [first, second]) {
        assert.ok(line.classList.contains('is-connecting')); assert.ok(line.classList.contains('is-filling'));
        assert.equal(line.values.get('--connection-duration'), runner.values.get('--runner-duration'));
        const span = parseFloat(line.values.get('--connection-span'));
        const localLeft = line.rect.left - h.list.rect.left;
        assert.equal(parseFloat(line.values.get('--connection-start-x')) + span + localLeft, parseFloat(runner.values.get('--runner-start-x')));
        assert.equal(parseFloat(line.values.get('--connection-end-x')) + span + localLeft, parseFloat(runner.values.get('--runner-end-x')));
    }
    assert.equal(h.lines[2].classList.contains('is-connecting'), false);
    runner.emit('animationend');
    for (const line of [first, second]) {
        assert.equal(line.classList.contains('is-connecting'), false); assert.equal(line.values.size, 0);
        assert.ok(line.classList.contains('is-complete'), 'The connection to the active point stays green');
    }
});
test('each subsequent approval only animates its new connection; interrupted transitions clean up', async () => {
    const h = fixture(); await h.submit(2, 1); h.runner().emit('animationend'); h.finishCelebration();
    await h.submit(3, 2);
    assert.ok(h.lines[2].classList.contains('is-connecting'));
    assert.equal(h.lines[0].classList.contains('is-connecting'), false);
    await h.submit(4, 4);
    assert.equal(h.lines[2].classList.contains('is-connecting'), false); assert.equal(h.lines[2].values.size, 0);
    assert.ok(h.lines[3].classList.contains('is-connecting'));
    h.resize(900); assert.ok(h.lines.every(line => !line.classList.contains('is-connecting') && line.values.size === 0));
});
test('the connection fill is prepared before scripts reload and uses the same hold and easing as the circle', () => {
    const dashboard = fs.readFileSync(path.join(root, 'wwwroot/js/dashboard.js'), 'utf8');
    assert.match(dashboard, /currentEditorPage\.replaceChildren\([^;]+;\s*window\.__hrmsRequisitionProgress\?\.prepareConnections\?\.\(\)/);
    assert.match(css, /@keyframes requisition-connection-fill\s*\{\s*0%, 12%/);
    assert.match(css, /requisition-connection-fill var\(--connection-duration, 900ms\)\s*cubic-bezier\(0\.22, 0\.72, 0\.19, 1\)/);
    assert.match(css, /\.recruitment-flow-line\s*\{[^}]*overflow: hidden/);
});
test('remaining width is assigned to connectors, and finished entrance animations cannot replay', () => {
    assert.match(css, /\.recruitment-flow-list\s*\{[^}]*width:\s*100%/);
    assert.match(css, /\.recruitment-flow-step:last-of-type\s*\{\s*flex:\s*0 0 auto/);
    assert.match(css, /\.recruitment-flow-line\s*\{[^}]*flex:\s*1 0 clamp/);
    const stepRule = css.match(/\.recruitment-flow-step\s*\{([^}]*)\}/)[1];
    assert.doesNotMatch(stepRule, /animation:/);
    assert.doesNotMatch(css.match(/\.recruitment-flow-line\.is-complete::after\s*\{([^}]*)\}/)[1], /animation:/);
    assert.match(css, /\.recruitment-flow-pill\s*\{[^}]*z-index:\s*2/);
    assert.match(css, /\.recruitment-flow-runner\s*\{[^}]*z-index:\s*1/);
});
