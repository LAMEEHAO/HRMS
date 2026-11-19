// Run with Node's test runner and Playwright on NODE_PATH. These are isolated
// browser fixtures using the real tracker CSS/JS; no HRMS records are submitted.
const { test, before, after } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { chromium } = require('playwright');
const root = path.resolve(__dirname, '../..');
const css = fs.readFileSync(path.join(root, 'wwwroot/css/recruitment-workflow.css'), 'utf8');
const script = fs.readFileSync(path.join(root, 'wwwroot/js/recruitment-workflow.js'), 'utf8');
const steps = ['Draft', 'Submitted', 'First approval', 'Final Super Admin approval', 'Approved'];
let browser;
before(async () => { browser = await chromium.launch({ headless: true }); });
after(async () => { await browser?.close(); });

function markup(active, complete, stopped = false) {
    return `<div class="recruitment-page"><section class="recruitment-flow" data-requisition-progress data-progress-active="${active}" data-progress-complete="${complete}" data-progress-stopped="${stopped}">
        <div class="recruitment-flow-scroll"><ol class="recruitment-flow-list">${steps.map((label, index) =>
        `<li class="recruitment-flow-step ${index <= complete ? 'is-complete' : ''} ${index === active ? 'is-current' : ''}" style="--step-index:${index}" data-progress-step="${index}">
        <span class="recruitment-flow-pill"><span class="recruitment-flow-marker">${index <= complete ? '✓' : index + 1}</span><span>${label}</span></span>
        ${index < steps.length - 1 ? `<i class="recruitment-flow-line ${index < active ? 'is-complete' : ''}"></i>` : ''}</li>`).join('')}</ol></div>
        </section><div class="company-validation-summary"></div><form data-requisition-form><button value="approve">Approve</button></form></div>`;
}
async function fixture(width, reducedMotion = 'no-preference') {
    const page = await browser.newPage({ viewport: { width, height: 500 }, reducedMotion });
    await page.route('**/*', route => route.abort());
    await page.setContent(`<style>*{box-sizing:border-box}body{margin:18px;font-family:Arial,sans-serif}${css}</style>${markup(0, 0)}`);
    await page.addScriptTag({ content: `window.t = (key, ...args) => key.replace(/\\{(\\d+)\\}/g, (m, i) => args[i] === undefined ? m : args[i]);` });
    await page.addScriptTag({ content: script });
    return page;
}
async function advance(page, active, complete, validation = '') {
    await page.evaluate(({ html, validation }) => {
        const form = document.querySelector('form');
        form.dispatchEvent(new SubmitEvent('submit', { bubbles: true, cancelable: true, submitter: form.querySelector('button') }));
        document.querySelector('.recruitment-page').outerHTML = html;
        document.querySelector('.company-validation-summary').textContent = validation;
        document.dispatchEvent(new CustomEvent('hrms:page-ready'));
    }, { html: markup(active, complete), validation });
}
async function endpoint(page, index) {
    return page.evaluate(index => {
        const list = document.querySelector('.recruitment-flow-list');
        const marker = list.querySelector(`[data-progress-step="${index}"] .recruitment-flow-marker`);
        const runner = list.querySelector('.recruitment-flow-runner');
        const a = list.getBoundingClientRect(), b = marker.getBoundingClientRect();
        return {
            expectedX: b.left - a.left + b.width / 2,
            expectedY: b.top - a.top + b.height / 2,
            x: parseFloat(runner.style.getPropertyValue('--runner-end-x')),
            y: parseFloat(runner.style.getPropertyValue('--runner-end-y')),
            size: parseFloat(runner.style.getPropertyValue('--runner-size')),
            markerSize: b.width,
            runnerLayer: Number(getComputedStyle(runner).zIndex),
            pillLayer: Number(getComputedStyle(marker.parentElement).zIndex)
        };
    }, index);
}
for (const width of [1440, 1024, 768, 390]) {
    test(`slide ends at the circle, without label overlap or trailing gap (${width}px)`, async () => {
        const page = await fixture(width);
        try {
            await advance(page, 4, 4);
            await page.waitForSelector('.recruitment-flow-runner');
            const end = await endpoint(page, 4);
            assert.ok(Math.abs(end.x - end.expectedX) < 0.1, JSON.stringify(end));
            assert.ok(Math.abs(end.y - end.expectedY) < 0.1, JSON.stringify(end));
            assert.ok(Math.abs(end.size - end.markerSize) < 0.1);
            assert.ok(end.pillLayer > end.runnerLayer, 'Runner must not cover pill text or tick');
            const layout = await page.evaluate(() => {
                const scroll = document.querySelector('.recruitment-flow-scroll');
                const list = document.querySelector('.recruitment-flow-list');
                const first = list.querySelector('.recruitment-flow-pill').getBoundingClientRect();
                const last = list.querySelector('[data-progress-step="4"] .recruitment-flow-pill').getBoundingClientRect();
                const bounds = list.getBoundingClientRect();
                return { trailing: bounds.right - last.right, leading: first.left - bounds.left,
                    visibleRight: scroll.getBoundingClientRect().right - last.right,
                    pageOverflow: document.documentElement.scrollWidth - innerWidth };
            });
            assert.ok(layout.trailing < 1, JSON.stringify(layout));
            assert.ok(Math.abs(layout.trailing - layout.leading) < 1);
            assert.ok(layout.visibleRight < 8, JSON.stringify(layout));
            assert.ok(layout.pageOverflow <= 1, 'Only the tracker should horizontally scroll on mobile');
            await page.waitForFunction(() => !document.querySelector('[data-requisition-progress]').classList.contains('is-advancing'));
            assert.equal(await page.locator('.recruitment-flow-runner').count(), 0);
            assert.ok(await page.evaluate(() => [...document.querySelectorAll('.recruitment-flow-step')].every(step => getComputedStyle(step).opacity === '1' && step.getAnimations().length === 0)), 'No entrance animation may replay after arrival');
        } finally { await page.close(); }
    });
}
test('all submit/first/final approval transitions use their circle centres', async () => {
    const page = await fixture(1440);
    try {
        for (const [active, complete] of [[2, 1], [3, 2], [4, 4]]) {
            await advance(page, active, complete);
            await page.waitForSelector('.recruitment-flow-runner');
            const end = await endpoint(page, active);
            assert.ok(Math.abs(end.x - end.expectedX) < 0.1);
            await page.waitForFunction(() => !document.querySelector('.recruitment-flow-runner'));
        }
    } finally { await page.close(); }
});
test('connector fill follows the circle at every sampled point and stays green on arrival', async () => {
    const page = await fixture(1440);
    try {
        await advance(page, 4, 4);
        await page.waitForSelector('.recruitment-flow-runner.is-running');
        const samples = await page.evaluate(() => {
            const runner = document.querySelector('.recruitment-flow-runner');
            const duration = parseFloat(runner.style.getPropertyValue('--runner-duration'));
            const animations = document.getAnimations();
            animations.forEach(animation => animation.pause());
            const results = [];
            for (const fraction of [.2, .5, .8]) {
                animations.forEach(animation => { animation.currentTime = duration * fraction; });
                const bounds = runner.getBoundingClientRect(), centre = bounds.left + bounds.width / 2;
                const lines = [...document.querySelectorAll('.recruitment-flow-line.is-connecting')];
                results.push(...lines.map(line => {
                    const fill = getComputedStyle(line, '::after'), transform = new DOMMatrixReadOnly(fill.transform);
                    return Math.abs(line.getBoundingClientRect().left + parseFloat(fill.width) + transform.m41 - centre);
                }));
            }
            animations.forEach(animation => { animation.currentTime = 0; animation.play(); });
            return results;
        });
        assert.equal(samples.length, 12);
        assert.ok(samples.every(error => error < 1), JSON.stringify(samples));
        await page.waitForFunction(() => !document.querySelector('.recruitment-flow-runner'));
        assert.equal(await page.locator('.is-connecting, .is-filling').count(), 0);
        assert.equal(await page.locator('.recruitment-flow-line.is-complete').count(), 4);
    } finally { await page.close(); }
});
test('resizing during the slide safely finishes without leaving an old-position dot', async () => {
    const page = await fixture(1440);
    try {
        await advance(page, 4, 4);
        await page.waitForSelector('.recruitment-flow-runner');
        await page.setViewportSize({ width: 1100, height: 500 });
        await page.waitForFunction(() => !document.querySelector('.recruitment-flow-runner'), undefined, { timeout: 500 });
    } finally { await page.close(); }
});
test('validation failures and reduced-motion preferences do not create a sliding dot', async () => {
    for (const reduced of ['no-preference', 'reduce']) {
        const page = await fixture(390, reduced);
        try {
            await advance(page, 2, 1, reduced === 'reduce' ? '' : 'Review the highlighted fields.');
            await page.waitForTimeout(100);
            assert.equal(await page.locator('.recruitment-flow-runner').count(), 0);
            assert.ok(await page.evaluate(() => !document.querySelector('[data-requisition-progress]').classList.contains('is-advancing')));
        } finally { await page.close(); }
    }
});
test('a second submission cancels the old runner and only animates the latest checkpoint', async () => {
    const page = await fixture(1440);
    try {
        await advance(page, 2, 1);
        await page.waitForSelector('.recruitment-flow-runner');
        await advance(page, 3, 2);
        await page.waitForSelector('.recruitment-flow-runner');
        assert.equal(await page.locator('.recruitment-flow-runner').count(), 1);
        const end = await endpoint(page, 3);
        assert.ok(Math.abs(end.x - end.expectedX) < 0.1);
        await page.waitForFunction(() => !document.querySelector('[data-requisition-progress]').classList.contains('is-advancing'));
        assert.equal(await page.locator('.is-celebrating').count(), 0);
    } finally { await page.close(); }
});
