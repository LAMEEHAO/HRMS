const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('./helpers/localized-vm.cjs');

const root = path.resolve(__dirname, '../..');
const script = fs.readFileSync(path.join(root, 'wwwroot/js/learning-quiz-timer.js'), 'utf8');

function setup({
    initialRemaining = 480,
    attached = true,
    expiredLabel = '0:00 (Time Expired)',
    expiredNotice = 'Time limit reached for this assessment. Submitting your answers now.',
    startMs = 1_700_000_000_000,
    context: existingContext = null
} = {}) {
    let nowMs = startMs;
    const intervals = existingContext ? existingContext._intervals : new Map();
    const docListeners = existingContext ? existingContext._docListeners : new Map();
    const winListeners = existingContext ? existingContext._winListeners : new Map();
    const formListeners = new Map();

    const timerClasses = new Set(initialRemaining <= 60 ? ['lms-timer-chip', 'is-warning'] : ['lms-timer-chip']);
    const statusClasses = new Set(['lms-alert', 'error', 'lms-hidden']);
    const submitButtons = [{ disabled: false }];
    let formSubmitted = 0;
    let isAttached = attached;

    const timerAttrs = {
        'data-remaining': String(initialRemaining),
        'data-expired-label': expiredLabel,
        'data-expired-notice': expiredNotice
    };

    const timerEl = {
        getAttribute: (name) => (name in timerAttrs ? timerAttrs[name] : null),
        classList: {
            add: (c) => timerClasses.add(c),
            remove: (c) => timerClasses.delete(c),
            contains: (c) => timerClasses.has(c)
        }
    };

    const displayEl = { textContent: '' };
    const statusEl = {
        textContent: '',
        classList: {
            add: (c) => statusClasses.add(c),
            remove: (c) => statusClasses.delete(c),
            contains: (c) => statusClasses.has(c)
        }
    };

    const formEl = {
        querySelectorAll: (selector) => (selector.includes('submit') ? submitButtons : []),
        addEventListener: (name, fn) => {
            if (!formListeners.has(name)) formListeners.set(name, new Set());
            formListeners.get(name).add(fn);
        },
        removeEventListener: (name, fn) => formListeners.get(name)?.delete(fn),
        submit: () => { formSubmitted++; }
    };

    const elements = {
        quizTimer: timerEl,
        timerDisplay: displayEl,
        quizSubmitForm: formEl,
        quizTimerStatus: statusEl
    };

    const addListener = (map, name, fn) => {
        if (!map.has(name)) map.set(name, new Set());
        map.get(name).add(fn);
    };
    const removeListener = (map, name, fn) => {
        map.get(name)?.delete(fn);
    };
    const dispatch = (map, name, event = {}) => {
        for (const fn of [...(map.get(name) || [])]) {
            fn(event);
        }
    };

    const context = existingContext || {
        _intervals: intervals,
        _docListeners: docListeners,
        _winListeners: winListeners,
        _state: { alertCalls: 0, nextIntervalId: 0, clearedCount: 0 },
        Date: { now: () => nowMs },
        setInterval: (fn, ms) => {
            const id = ++context._state.nextIntervalId;
            intervals.set(id, { fn, ms });
            return id;
        },
        clearInterval: (id) => {
            if (intervals.delete(id)) {
                context._state.clearedCount++;
            }
        },
        alert: () => {
            context._state.alertCalls++;
        },
        document: {
            getElementById: (id) => elements[id] || null,
            body: {
                contains: (el) => isAttached && el === timerEl
            },
            addEventListener: (name, fn) => addListener(docListeners, name, fn),
            removeEventListener: (name, fn) => removeListener(docListeners, name, fn)
        },
        window: {
            addEventListener: (name, fn) => addListener(winListeners, name, fn),
            removeEventListener: (name, fn) => removeListener(winListeners, name, fn)
        }
    };

    if (existingContext) {
        nowMs = context.Date.now();
        context.document.getElementById = (id) => elements[id] || null;
        context.document.body = { contains: (el) => isAttached && el === timerEl };
    }

    vm.runInNewContext(script, context);

    return {
        context,
        timerClasses,
        statusClasses,
        displayEl,
        statusEl,
        submitButtons,
        intervals,
        docListeners,
        winListeners,
        formListeners,
        get formSubmitted() { return formSubmitted; },
        get alertCalls() { return context._state.alertCalls; },
        advanceMs: (ms) => {
            nowMs += ms;
            context.Date.now = () => nowMs;
        },
        tickInterval: () => {
            for (const entry of [...intervals.values()]) {
                entry.fn();
            }
        },
        triggerDoc: (name) => dispatch(docListeners, name),
        triggerWin: (name) => dispatch(winListeners, name),
        triggerForm: (name) => dispatch(formListeners, name),
        detach: () => { isAttached = false; }
    };
}

test('resynchronizes from wall-clock elapsed time when returning from a throttled background tab', () => {
    const s = setup({ initialRemaining: 480 });
    assert.equal(s.displayEl.textContent, '8:00');
    assert.equal(s.timerClasses.has('is-warning'), false);
    assert.equal(s.intervals.size, 1);

    // Simulate 5 real minutes passing while interval ticks were suspended
    s.advanceMs(300_000);
    s.triggerDoc('visibilitychange');

    assert.equal(s.displayEl.textContent, '3:00');
    assert.equal(s.formSubmitted, 0);
    assert.equal(s.alertCalls, 0);
});

test('expires immediately without blocking alert when returning 10+ minutes after 8-minute timer started', () => {
    for (const resumeEvent of [
        (s) => s.triggerDoc('visibilitychange'),
        (s) => s.triggerWin('focus'),
        (s) => s.triggerWin('pageshow')
    ]) {
        const s = setup({ initialRemaining: 480 });
        s.advanceMs(620_000); // > 10 minutes elapsed
        resumeEvent(s);

        assert.equal(s.displayEl.textContent, '0:00 (Time Expired)');
        assert.equal(s.timerClasses.has('is-warning'), true);
        assert.equal(s.statusEl.textContent, 'Time limit reached for this assessment. Submitting your answers now.');
        assert.equal(s.statusClasses.has('lms-hidden'), false);
        assert.equal(s.submitButtons[0].disabled, true);
        assert.equal(s.formSubmitted, 1);
        assert.equal(s.alertCalls, 0);
        assert.equal(s.intervals.size, 0);
        assert.equal(s.context.window.__hrmsQuizTimerCleanup, null);
    }
});

test('applies warning style immediately when remaining time starts at or below 60 seconds', () => {
    const s = setup({ initialRemaining: 45 });
    assert.equal(s.displayEl.textContent, '0:45');
    assert.equal(s.timerClasses.has('is-warning'), true);
});

test('cleans up interval and listeners on smooth navigation away without submitting', () => {
    const s = setup({ initialRemaining: 480 });
    assert.equal(s.intervals.size, 1);
    assert.equal(s.docListeners.get('visibilitychange')?.size, 1);
    assert.equal(s.winListeners.get('focus')?.size, 1);

    // Navigate away via smooth navigation: DOM node removed and hrms:page-ready fires
    s.detach();
    s.triggerDoc('hrms:page-ready');

    assert.equal(s.intervals.size, 0);
    assert.equal(s.docListeners.get('visibilitychange')?.size, 0);
    assert.equal(s.docListeners.get('hrms:page-ready')?.size, 0);
    assert.equal(s.winListeners.get('focus')?.size, 0);
    assert.equal(s.winListeners.get('pageshow')?.size, 0);

    // Even if time later passes beyond deadline, detached timer never submits anything
    s.advanceMs(700_000);
    s.triggerDoc('visibilitychange');
    assert.equal(s.formSubmitted, 0);
});

test('re-initializing across smooth navigation cleans up prior timer instead of stacking intervals', () => {
    const first = setup({ initialRemaining: 480 });
    assert.equal(first.intervals.has(1), true);

    const second = setup({ initialRemaining: 120, context: first.context });

    assert.equal(second.context._state.clearedCount, 1);
    assert.equal(second.intervals.has(1), false);
    assert.equal(second.intervals.has(2), true);
    assert.equal(second.intervals.size, 1);
    assert.equal(second.docListeners.get('visibilitychange')?.size, 1);
    assert.equal(second.displayEl.textContent, '2:00');
});

test('manual submit stops the timer cleanly and prevents duplicate auto-submit', () => {
    const s = setup({ initialRemaining: 30 });
    s.triggerForm('submit');

    assert.equal(s.intervals.size, 0);
    s.advanceMs(60_000);
    s.tickInterval();
    s.triggerWin('focus');
    assert.equal(s.formSubmitted, 0);
});

test('Quiz.cshtml uses external non-blocking quiz timer script with required metadata', () => {
    const cshtml = fs.readFileSync(path.join(root, 'Pages/Learning/Quiz.cshtml'), 'utf8');
    assert.match(cshtml, /<script src="~\/js\/learning-quiz-timer\.js" asp-append-version="true"><\/script>/);
    assert.match(cshtml, /id="quizTimer"/);
    assert.match(cshtml, /data-remaining="@Model\.RemainingSeconds"/);
    assert.match(cshtml, /data-expired-label="@L\["0:00 \(Time Expired\)"\]"/);
    assert.match(cshtml, /data-expired-notice="@L\["Time limit reached for this assessment\. Submitting your answers now\."\]"/);
    assert.match(cshtml, /id="quizTimerStatus"/);
    assert.doesNotMatch(cshtml, /\balert\s*\(/);
});
