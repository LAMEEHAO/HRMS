// Rejection confirmation uses DOM doubles; no database or outbound messages.
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('./helpers/localized-vm.cjs');
const path = require('node:path');
const root = path.resolve(__dirname, '../..');
const script = fs.readFileSync(path.join(root, 'wwwroot/js/requisition-rejection.js'), 'utf8');

function fixture({ fallback, reason = 'Budget review required' } = {}) {
    const listeners = new Map();
    const nodes = {};
    for (const key of ['[data-rejection-reason-text]', '[data-rejection-reason-preview]', '[data-reject-cancel]'])
        nodes[key] = { textContent: '', hidden: false, focus() { this.focused = true; } };
    const dialog = { open: false, handlers: {}, querySelector: key => nodes[key],
        addEventListener(type, fn) { this.handlers[type] = fn; },
        showModal() { this.open = true; },
        close() { this.open = false; this.handlers.close?.(); } };
    const form = { isConnected: true, dataset: {}, submissions: [],
        querySelector: () => ({ value: reason }),
        requestSubmit(button) {
            const e = emit('submit', { target: form, submitter: button });
            if (!e.defaultPrevented) this.submissions.push(button);
        } };
    const reject = { form, value: 'reject', name: 'Input.Action', isConnected: true, disabled: false,
        matches: key => key === '[data-confirm-rejection]', focus() { this.focused = true; },
        closest: key => key === '[data-confirm-rejection]' ? reject : null };
    const confirm = { closest: key => key === '[data-reject-confirm]' ? confirm : null };
    const cancel = { closest: key => key === '[data-reject-cancel]' ? cancel : null };
    function emit(type, fields) {
        const e = { defaultPrevented: false, propagationStopped: false,
            preventDefault() { this.defaultPrevented = true; },
            stopImmediatePropagation() { this.propagationStopped = true; }, ...fields };
        for (const fn of listeners.get(type) || []) { fn(e); if (e.propagationStopped) break; }
        return e;
    }
    const document = { querySelector: () => fallback === undefined ? dialog : null,
        addEventListener(type, fn) { const list = listeners.get(type) || []; list.push(fn); listeners.set(type, list); } };
    const window = { confirm: () => fallback };
    const context = { window, document, WeakSet };
    vm.runInNewContext(script, context);
    return { form, reject, dialog, nodes, emit, window, context,
        clickReject: () => emit('click', { target: reject }),
        cancel: () => emit('click', { target: cancel }),
        confirm: () => emit('click', { target: confirm }) };
}
test('clicking reject opens confirmation, focuses Cancel and submits nothing', () => {
    const h = fixture({ reason: '<strong>Private reason</strong>' });
    const e = h.clickReject();
    assert.equal(e.defaultPrevented, true); assert.equal(e.propagationStopped, true);
    assert.equal(h.dialog.open, true); assert.equal(h.nodes['[data-reject-cancel]'].focused, true);
    assert.equal(h.nodes['[data-rejection-reason-text]'].textContent, '<strong>Private reason</strong>');
    assert.equal(h.form.submissions.length, 0);
});
test('Cancel and Escape close without rejection and return focus to the original button', () => {
    const h = fixture(); h.clickReject(); h.cancel();
    assert.equal(h.dialog.open, false); assert.equal(h.form.submissions.length, 0); assert.equal(h.reject.focused, true);
    h.clickReject(); h.dialog.close(); // Native Escape emits close.
    h.confirm(); assert.equal(h.form.submissions.length, 0);
});
test('Confirm submits once using the original form/action and then clears confirmation', () => {
    const h = fixture(); h.clickReject(); h.clickReject(); h.confirm(); h.confirm();
    assert.deepEqual(h.form.submissions, [h.reject]);
    assert.equal(h.dialog.open, false); assert.equal(h.form.dataset.rejectionConfirmed, undefined);
    h.form.requestSubmit(h.reject); assert.equal(h.form.submissions.length, 1); assert.equal(h.dialog.open, true);
});
test('keyboard/programmatic rejection requires confirmation while other actions continue normally', () => {
    const h = fixture(); h.form.requestSubmit(h.reject); assert.equal(h.form.submissions.length, 0);
    h.cancel(); const approval = { value: 'approve', matches: () => false };
    h.form.requestSubmit(approval); assert.deepEqual(h.form.submissions, [approval]);
});
test('detached forms, disabled buttons and submissions already in flight cannot reject again', () => {
    const h = fixture(); h.clickReject(); h.form.isConnected = false; h.confirm(); assert.equal(h.form.submissions.length, 0);
    const busy = fixture(); busy.form.dataset.smoothSubmitting = 'true'; busy.clickReject(); assert.equal(busy.dialog.open, false);
    const disabled = fixture(); disabled.reject.disabled = true; disabled.clickReject(); assert.equal(disabled.dialog.open, false);
});
test('native fallback still requires confirmation and singleton loading does not duplicate submissions', () => {
    const cancel = fixture({ fallback: false }); cancel.clickReject(); assert.equal(cancel.form.submissions.length, 0);
    const confirm = fixture({ fallback: true }); vm.runInNewContext(script, confirm.context);
    confirm.clickReject(); assert.equal(confirm.form.submissions.length, 1);
});
