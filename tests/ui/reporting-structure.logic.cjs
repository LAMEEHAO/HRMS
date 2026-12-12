const { test } = require('node:test');
const assert = require('node:assert/strict');
const { buildBranches, wheelZoom } = require('../../wwwroot/js/reporting-structure.js');

function row(personId, superiorId, reportingDepth) {
    return { dataset: { personId, superiorId, reportingDepth } };
}

function build(rows) {
    return buildBranches(rows, () => {
        const children = [];
        return { children, list: { append: child => children.push(child) } };
    });
}

test('the chart groups each employee under their actual manager', () => {
    const root = row('1', '', '0');
    const manager = row('2', '1', '1');
    const direct = row('3', '1', '1');
    const indirect = row('4', '2', '2');
    const { parents, branches } = build([root, manager, indirect, direct]);
    assert.deepEqual(branches.get(root).children, [manager, direct]);
    assert.deepEqual(branches.get(manager).children, [indirect]);
    assert.equal(parents.get(indirect), manager);
});

test('filters do not connect an employee to an unrelated adjacent row', () => {
    const root = row('1', '', '0');
    const withoutManager = row('3', '2', '2');
    const { parents, branches } = build([root, withoutManager]);
    assert.equal(parents.size, 0);
    assert.equal(branches.size, 0);
});

test('self links and circular back links do not make circular branches', () => {
    const root = row('1', '2', '0');
    const child = row('2', '1', '1');
    const self = row('3', '3', '0');
    const { parents, branches } = build([root, child, self]);
    assert.deepEqual([...parents], [[child, root]]);
    assert.equal(branches.size, 1);
});

function wheel(deltaY, options = {}, scale = 1) {
    return wheelZoom({ deltaX: 0, deltaY, deltaMode: 0, ...options }, scale, 500);
}

test('vertical wheel and Ctrl-wheel trackpad pinch zoom in and out', () => {
    assert.ok(wheel(-60) > 1);
    assert.ok(wheel(60) < 1);
    assert.ok(wheel(-50, { deltaX: 60, ctrlKey: true }) > 1);
});

test('horizontal and shift-wheel gestures remain available to scroll', () => {
    assert.equal(wheel(2, { deltaX: 40 }), null);
    assert.equal(wheel(40, { shiftKey: true }), null);
    assert.equal(wheel(0), null);
});

test('wheel zoom normalizes deltas and stays within 25–200 percent', () => {
    assert.equal(wheel(-1000, {}, 1.99), 2);
    assert.equal(wheel(1000, {}, .26), .25);
    assert.equal(wheel(-4, { deltaMode: 1 }), wheel(-64));
});
