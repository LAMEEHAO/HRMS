(() => {
    'use strict';
    if (window.hrmsNotifications) { window.hrmsNotifications.attachCentre(); return; }
    const root = document.querySelector('[data-notification-root]');
    if (!root) return;
    const endpoint = root.dataset.notificationUrl;
    const toggle = root.querySelector('[data-notification-toggle]');
    const dropdown = root.querySelector('.notification-dropdown');
    let connection, tab = 'unread', page = 1, pages = 1, seq = 0, centreSeq = 0, timer, debounced, refreshing = false;
    const node = (tag, text, cls) => { const el = document.createElement(tag); if (text) el.textContent = text; if (cls) el.className = cls; return el; };
    async function request(handler, params = {}, post = false) {
        const query = new URLSearchParams({ handler, ...(!post ? params : {}) });
        const response = await fetch(endpoint + '?' + query, { credentials: 'same-origin', cache: 'no-store',
            headers: post ? { 'RequestVerificationToken': root.dataset.token, 'Content-Type': 'application/x-www-form-urlencoded' } : { Accept: 'application/json' },
            method: post ? 'POST' : 'GET', body: post ? new URLSearchParams(params) : undefined });
        if (!response.ok || response.redirected || !response.headers.get('content-type')?.includes('application/json')) throw new Error('unavailable');
        return response.json();
    }
    function render(list, items) {
        list.replaceChildren();
        if (!items.length) { list.append(node('p', 'You’re all caught up. No notifications here.', 'notification-status')); return; }
        for (const item of items) {
            const row = node('article', '', 'notification-item' + (!item.read ? ' is-unread' : ''));
            const main = node('div'); main.append(node('h3', item.title), node('p', item.summary));
            const date = new Date(item.createdAt); main.append(node('small', item.company + ' · ' + item.category + ' · ' + date.toLocaleString()));
            if (item.actionRequired || item.resolved) main.append(node('span', item.actionRequired ? 'Action required' : 'Task resolved', 'notification-task' + (item.resolved ? ' is-resolved' : '')));
            main.append(document.createElement('br'));
            const link = node('a', 'View record');
            const url = new URL(item.url, location.origin);
            if (url.origin === location.origin && url.pathname.startsWith('/Dashboard/')) link.href = url.href;
            // Opening is intentionally a read-only GET. Mark-read is a separate action.
            main.append(link);
            const read = node('button', item.read ? 'Mark unread' : 'Mark read', 'notification-read'); read.type = 'button';
            read.addEventListener('click', async () => {
                read.disabled = true;
                try { await request('Read', { id: item.id, read: !item.read }, true); await refresh(); }
                catch { read.textContent = 'Retry'; } finally { read.disabled = false; }
            }); row.append(main, read); list.append(row);
        }
    }
    async function refresh() {
        const current = ++seq;
        try {
            const data = dropdown.hidden ? await request('Count') : await request('Inbox', { read: tab === 'unread' ? 'unread' : '', size: 8 });
            if (current !== seq) return;
            const count = root.querySelector('[data-notification-count]'); count.hidden = data.unreadCount === 0; count.textContent = data.unreadCount > 99 ? '99+' : String(data.unreadCount);
            toggle.setAttribute('aria-label', 'Notifications, ' + data.unreadCount + ' unread');
            root.querySelector('[data-notification-status]').textContent = '';
            if (!dropdown.hidden) render(root.querySelector('[data-notification-list]'), data.items);
            await refreshCentre();
        } catch {
            root.querySelector('[data-notification-count]').hidden = true;
            toggle.setAttribute('aria-label', 'Notifications unavailable');
            root.querySelector('[data-notification-list]').replaceChildren();
            root.querySelector('[data-notification-status]').textContent = 'Notifications are temporarily unavailable. They will retry automatically.';
        }
    }
    async function refreshCentre() {
        const centre = document.querySelector('[data-notification-centre]'); if (!centre) return;
        if (!centre.querySelector('[data-notification-centre-list]').hasChildNodes()) centre.querySelector('[data-notification-centre-status]').textContent = 'Loading notifications…';
        const current = ++centreSeq;
        const filters = Object.fromEntries(new FormData(centre.querySelector('[data-notification-filters]')));
        try {
            const data = await request('Inbox', { ...filters, page, size: 20 });
            if (current !== centreSeq || !centre.isConnected) return;
            page = data.page; pages = data.pages;
            render(centre.querySelector('[data-notification-centre-list]'), data.items);
            centre.querySelector('[data-notification-pages]').textContent = 'Page ' + page + ' of ' + pages + ' · ' + data.total + ' notifications';
            centre.querySelector('[data-notification-previous]').disabled = page <= 1;
            centre.querySelector('[data-notification-next]').disabled = page >= pages;
            centre.querySelector('[data-notification-centre-status]').textContent = 'Reading a notification does not complete its task.';
        } catch { centre.querySelector('[data-notification-centre-list]').replaceChildren(); centre.querySelector('[data-notification-centre-status]').textContent = 'Could not load notifications. Please try again.'; }
    }
    function attachCentre() {
        const centre = document.querySelector('[data-notification-centre]');
        if (!centre || centre.dataset.bound) return; centre.dataset.bound = 'true'; page = 1;
        centre.querySelector('[data-notification-filters]').addEventListener('submit', event => { event.preventDefault(); page = 1; refreshCentre(); });
        centre.querySelector('[data-notification-previous]').addEventListener('click', () => { page = Math.max(1, page - 1); refreshCentre(); });
        centre.querySelector('[data-notification-next]').addEventListener('click', () => { page = Math.min(pages, page + 1); refreshCentre(); });
        for (const form of centre.querySelectorAll('[data-notification-preference]')) form.addEventListener('submit', async event => {
            event.preventDefault(); const status = form.querySelector('[role=status]'); const button = form.querySelector('button'); button.disabled = true;
            try { await request('Preference', Object.fromEntries(new FormData(form)), true); status.textContent = 'Saved'; refresh(); }
            catch { status.textContent = 'Could not save. Please retry.'; } finally { button.disabled = false; }
        });
        const delivery = centre.querySelector('[data-notification-delivery]');
        async function deliveryStatus() {
            const status = delivery.querySelector('[data-notification-delivery-status]');
            try {
                const data = await request('Delivery');
                status.textContent = data.deliveries.map(x => x.status + ': ' + x.count + (x.errorCode ? ' (' + x.errorCode + ')' : '')).join(' · ') || 'No email deliveries yet.';
                if (data.isSystem) status.textContent += ' · Routing failures: ' + data.routingFailures + ' · Events without eligible recipients: ' + data.unroutedEvents;
            } catch { status.textContent = 'Could not check delivery status.'; }
        }
        delivery.addEventListener('toggle', () => { if (delivery.open) deliveryStatus(); });
        delivery.querySelector('[data-notification-retry]').addEventListener('click', async event => {
            event.currentTarget.disabled = true;
            try { await request('Retry', {}, true); await deliveryStatus(); } catch { delivery.querySelector('p').textContent = 'Could not retry delivery.'; }
            finally { event.currentTarget.disabled = false; }
        });
        refreshCentre();
    }
    function scheduleRefresh() { clearTimeout(debounced); debounced = setTimeout(refresh, 150); }
    toggle.addEventListener('click', () => { dropdown.hidden = !dropdown.hidden; toggle.setAttribute('aria-expanded', String(!dropdown.hidden)); if (!dropdown.hidden) refresh(); });
    for (const button of root.querySelectorAll('[data-notification-tab]')) button.addEventListener('click', () => { tab = button.dataset.notificationTab; for (const b of root.querySelectorAll('[data-notification-tab]')) b.setAttribute('aria-pressed', String(b === button)); refresh(); });
    document.addEventListener('click', async event => {
        const button = event.target.closest('[data-notification-read-all]');
        if (button) { button.disabled = true; try { await request('ReadAll', {}, true); await refresh(); } catch { root.querySelector('[data-notification-status]').textContent = 'Could not mark notifications read.'; } finally { button.disabled = false; } }
        else if (!root.contains(event.target)) { dropdown.hidden = true; toggle.setAttribute('aria-expanded', 'false'); }
    });
    document.addEventListener('keydown', event => { if (event.key === 'Escape' && !dropdown.hidden) { dropdown.hidden = true; toggle.setAttribute('aria-expanded', 'false'); toggle.focus(); } });
    document.addEventListener('hrms:page-ready', attachCentre);
    document.addEventListener('visibilitychange', () => { if (!document.hidden) scheduleRefresh(); });
    window.addEventListener('online', scheduleRefresh);
    async function startHub() {
        if (!window.signalR) return;
        connection = new signalR.HubConnectionBuilder().withUrl('/notifications/hub').withAutomaticReconnect([0, 2000, 10000, 30000]).configureLogging(signalR.LogLevel.None).build();
        connection.on('InboxChanged', scheduleRefresh);
        connection.onreconnecting(() => { root.dataset.realtime = 'reconnecting'; });
        connection.onclose(() => { root.dataset.realtime = 'refresh'; });
        connection.onreconnected(() => { root.dataset.realtime = 'connected'; scheduleRefresh(); });
        try { await connection.start(); root.dataset.realtime = 'connected'; scheduleRefresh(); } catch { root.dataset.realtime = 'refresh'; }
    }
    // One timer per document. Hidden documents do not poll; reconnection always reloads DB state.
    function beginPolling() { clearInterval(timer); timer = setInterval(async () => {
        if (document.hidden || refreshing) return; refreshing = true;
        try {
            if (window.signalR && connection?.state === window.signalR.HubConnectionState.Disconnected)
                await connection.start().then(() => { root.dataset.realtime = 'connected'; }).catch(() => {});
            await refresh();
        } finally { refreshing = false; }
    }, 60000); }
    let stopping = Promise.resolve();
    window.addEventListener('pagehide', () => { clearInterval(timer); clearTimeout(debounced); stopping = connection?.stop() ?? Promise.resolve(); });
    window.addEventListener('pageshow', event => {
        if (!event.persisted) return;
        stopping.then(() => {
            beginPolling(); scheduleRefresh();
            if (window.signalR && connection?.state === window.signalR.HubConnectionState.Disconnected)
                connection.start().then(() => { root.dataset.realtime = 'connected'; scheduleRefresh(); }).catch(() => {});
        });
    });
    window.hrmsNotifications = { attachCentre };
    beginPolling(); attachCentre(); refresh(); startHub();
})();
