// Real-browser UI fixtures only. POST/redirects are intercepted; no HRMS records
// or emails are touched. Run with Playwright available on NODE_PATH.
const { test, before, after } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { chromium } = require('playwright');
const root = path.resolve(__dirname, '../..');
const files = new Map([
    ['/js/dashboard.js', 'wwwroot/js/dashboard.js'],
    ['/js/dashboard-toasts.js', 'wwwroot/js/dashboard-toasts.js'],
    ['/js/recruitment-workflow.js', 'wwwroot/js/recruitment-workflow.js'],
    ['/css/dashboard.css', 'wwwroot/css/dashboard.css'],
    ['/css/dashboard-toasts.css', 'wwwroot/css/dashboard-toasts.css'],
    ['/css/recruitment-workflow.css', 'wwwroot/css/recruitment-workflow.css']
].map(([url, file]) => [url, fs.readFileSync(path.join(root, file), 'utf8')]));
const labels = ['Draft', 'Submitted', 'First approval', 'Final Super Admin approval', 'Approved'];
let browser;
before(async () => { browser = await chromium.launch({ headless: true }); });
after(async () => { await browser?.close(); });
const url = 'https://hrms.test/Dashboard/hr/recruitment-workflow/requisitions';
function html({ approved = false, error = '' } = {}) {
    return `<!doctype html><html><head><meta name="viewport" content="width=device-width,initial-scale=1">
        <link rel="stylesheet" href="/css/dashboard.css"><link rel="stylesheet" href="/css/dashboard-toasts.css">
        <link rel="stylesheet" href="/css/recruitment-workflow.css"><style>
        body{margin:0}.dashboard-shell{display:block}.dashboard-main{height:100vh;overflow:auto;margin:0}
        .dashboard-page-content{width:100%;padding:24px}.company-form-grid{display:block}
        .test-spacer{height:350px}.test-records{height:1200px}.company-form-grid textarea{width:100%;height:130px}
        </style></head><body><div data-dashboard-shell class="dashboard-shell"><main class="dashboard-main">
        <div class="dashboard-page-content"><div class="recruitment-page"><h1>Requisitions</h1><div class="test-spacer"></div>
        ${approved ? '<div class="company-alert success"><p>Changes saved.</p></div>' : ''}
        <section class="recruitment-flow" data-requisition-progress data-progress-active="${approved ? 4 : 3}" data-progress-complete="${approved ? 4 : 2}">
        <div class="recruitment-flow-scroll" data-smooth-scroll-key="tracker"><ol class="recruitment-flow-list">${labels.map((label, index) =>
            `<li class="recruitment-flow-step ${index <= (approved ? 4 : 2) ? 'is-complete' : ''} ${index === (approved ? 4 : 3) ? 'is-current' : ''}" data-progress-step="${index}">
            <span class="recruitment-flow-pill"><span class="recruitment-flow-marker">${index <= (approved ? 4 : 2) ? '✓' : index + 1}</span><span>${label}</span></span>
            ${index < 4 ? '<i class="recruitment-flow-line"></i>' : ''}</li>`).join('')}</ol></div></section>
        <div class="company-validation-summary">${error}</div><section id="requisition-editor" class="content-card">
        <h2>REQ-2026-11</h2><form method="post" action="${url}" data-smooth-submit="requisition" data-requisition-form>
        <input name="__RequestVerificationToken" type="hidden" value="fixture-token">
        ${approved ? '<div style="height:32px">Approved</div>' : ''}
        <div class="company-form-grid"><label>Justification<textarea name="Input.Description" id="justification">test</textarea></label>
        <label>Approval comment<textarea name="Input.Comment"></textarea></label></div>
        ${approved ? '' : '<button id="approve" name="action" value="approve">Approve</button>'}</form></section>
        <div class="test-records"></div></div></div></main></div>
        <script src="/js/dashboard-toasts.js"></script><script src="/js/dashboard.js"></script><script src="/js/recruitment-workflow.js"></script></body></html>`;
}
async function fixture(width, validation = '') {
    const page = await browser.newPage({ viewport: { width, height: 780 } });
    page.on('pageerror', error => console.error('Browser fixture error:', error.message));
    await page.addInitScript(() => { window.t = (key, ...args) => key.replace(/\{(\d+)\}/g, (m, i) => args[i] === undefined ? m : args[i]); });
    // Model the final fetch response after a redirect without resolving the
    // synthetic hrms.test host outside Playwright's intercepted routes.
    await page.addInitScript(() => {
        const fetch = window.fetch.bind(window);
        window.fetch = async (...args) => {
            const response = await fetch(...args);
            const finalUrl = response.headers.get('x-fixture-final-url');
            if (!finalUrl) return response;
            return new Proxy(response, { get(target, name) {
                if (name === 'url') return finalUrl;
                if (name === 'redirected') return true;
                const value = Reflect.get(target, name, target);
                return typeof value === 'function' ? value.bind(target) : value;
            } });
        };
    });
    const posts = [];
    await page.route('https://hrms.test/**', async route => {
        const request = route.request(), pathname = new URL(request.url()).pathname;
        if (files.has(pathname)) return route.fulfill({ contentType: pathname.endsWith('.css') ? 'text/css' : 'text/javascript', body: files.get(pathname) });
        if (request.method() === 'POST') {
            const submitted = new Response(request.postDataBuffer(), {
                headers: { 'content-type': request.headers()['content-type'] }
            });
            posts.push(await submitted.formData());
            if (validation) return route.fulfill({ contentType: 'text/html', body: html({ error: validation }) });
            return route.fulfill({ contentType: 'text/html; charset=utf-8', headers: { 'x-fixture-final-url': `${url}?mode=view&id=11` }, body: html({ approved: true }) });
        }
        return route.fulfill({ contentType: 'text/html', body: html({ approved: new URL(request.url()).searchParams.has('id') }) });
    });
    await page.goto(url);
    await page.locator('#approve').scrollIntoViewIfNeeded();
    return { page, posts };
}
for (const width of [1440, 390]) {
    test(`approval redirects update in-place and preserve the visible request fields (${width}px)`, async () => {
        const { page, posts } = await fixture(width);
        try {
            const before = await page.locator('#justification').boundingBox();
            await page.evaluate(() => {
                window.originalPage = document.querySelector('.recruitment-page');
                window.originalStyles = [...document.querySelectorAll('link[rel="stylesheet"]')];
            });
            await page.locator('#approve').click();
            await page.waitForSelector('.hrms-toast-success.is-visible');
            await page.waitForFunction(() => document.querySelector('.dashboard-page-content').getAttribute('aria-busy') !== 'true');
            await page.waitForFunction(() => document.querySelector('[data-requisition-progress]').dataset.progressActive === '4');
            const after = await page.locator('#justification').boundingBox();
            assert.ok(Math.abs(before.y - after.y) < 2, `${before.y} => ${after.y}`);
            assert.equal(posts.length, 1); assert.equal(posts[0].get('action'), 'approve');
            assert.equal(posts[0].get('__RequestVerificationToken'), 'fixture-token');
            assert.ok(await page.evaluate(() => window.originalPage === document.querySelector('.recruitment-page') && window.originalStyles.every(link => link.isConnected)));
            const position = await page.locator('.hrms-toast-success').boundingBox();
            assert.ok(position.x + position.width > width - 28);
            assert.ok(position.y + position.height > 740, 'Feedback belongs at the bottom right');
            await page.waitForSelector('.recruitment-flow-runner', { state: 'detached' });
            await page.waitForSelector('.hrms-toast-success', { state: 'detached', timeout: 7000 });
        } finally { await page.close(); }
    });
}
test('validation errors toast without advancing the checkpoint or moving the editor', async () => {
    const { page } = await fixture(1440, 'Add an approval comment.');
    try {
        const before = await page.locator('#justification').boundingBox();
        await page.locator('#approve').click();
        await page.waitForSelector('.hrms-toast-error.is-visible');
        const after = await page.locator('#justification').boundingBox();
        assert.ok(Math.abs(before.y - after.y) < 2);
        assert.equal(await page.locator('[data-requisition-progress]').getAttribute('data-progress-active'), '3');
        assert.equal(await page.locator('.recruitment-flow-runner').count(), 0);
        assert.ok(await page.locator('.company-validation-summary').isHidden());
        await page.locator('.hrms-toast-close').click();
        await page.waitForSelector('.hrms-toast-error', { state: 'detached' });
    } finally { await page.close(); }
});
