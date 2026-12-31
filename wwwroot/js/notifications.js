(() => {
    'use strict';
    if (window.hrmsNotifications) { window.hrmsNotifications.attachCentre(); return; }
    const root = document.querySelector('[data-notification-root]');
    if (!root) return;
    const endpoint = root.dataset.notificationUrl;
    const toggle = root.querySelector('[data-notification-toggle]');
    const dropdown = root.querySelector('.notification-dropdown');
    let connection, tab = 'unread', page = 1, pages = 1, seq = 0, centreSeq = 0, timer, debounced, refreshing = false, latestUnread = null;
    const node = (tag, text, cls) => { const el = document.createElement(tag); if (text) el.textContent = text; if (cls) el.className = cls; return el; };
    async function request(handler, params = {}, post = false) {
        const query = new URLSearchParams({ handler, ...(!post ? params : {}) });
        const response = await fetch(endpoint + '?' + query, { credentials: 'same-origin', cache: 'no-store',
            headers: post ? { 'RequestVerificationToken': root.dataset.token, 'Content-Type': 'application/x-www-form-urlencoded' } : { Accept: 'application/json' },
            method: post ? 'POST' : 'GET', body: post ? new URLSearchParams(params) : undefined });
        if (!response.ok || response.redirected || !response.headers.get('content-type')?.includes('application/json')) throw new Error('unavailable');
        return response.json();
    }
    const categoryNames = { communications: t('Announcements'), recruitment: t('Recruitment'), leave: t('Leave'), payroll: t('Payroll'), assets: t('Assets'), onboarding: t('Onboarding'), appraisal: t('Appraisal') };
    const iconPaths = {
        communications: 'M18 8a6 6 0 0 0-12 0c0 7-3 7-3 9h18c0-2-3-2-3-9M10 21h4',
        recruitment: 'M8 6V4h8v2M3 7h18v13H3zM3 12h18M10 12v3h4v-3',
        leave: 'M4 5h16v16H4zM8 3v4M16 3v4M4 10h16M8 14h3M8 17h6',
        payroll: 'M6 3h12v18l-3-2-3 2-3-2-3 2zM9 7h6M9 11h6M9 15h3',
        assets: 'm3 7 9-4 9 4v10l-9 4-9-4zM3 7l9 4 9-4M12 11v10',
        onboarding: 'M15 7a3 3 0 1 1-6 0 3 3 0 0 1 6 0M4 21v-2a6 6 0 0 1 12 0v2M17 11l2 2 4-4',
        appraisal: 'M12 3l2.6 5.3 5.9.9-4.3 4.2 1 5.9L12 16.5l-5.2 2.8 1-5.9-4.3-4.2 5.9-.9z',
        general: 'M18 8a6 6 0 0 0-12 0c0 7-3 7-3 9h18c0-2-3-2-3-9M10 21h4'
    };
    function relativeTime(date) {
        if (Number.isNaN(date.getTime())) return t('Date unavailable');
        const minutes = Math.max(0, Math.floor((Date.now() - date.getTime()) / 60000));
        if (minutes < 1) return t('Just now');
        if (minutes < 60) return t('{0} min ago', minutes);
        const hours = Math.floor(minutes / 60);
        if (hours < 24) return hours === 1 ? t('{0} hour ago', hours) : t('{0} hours ago', hours);
        const days = Math.floor(hours / 24);
        return days < 7 ? (days === 1 ? t('{0} day ago', days) : t('{0} days ago', days)) : date.toLocaleDateString();
    }
    function icon(path) {
        const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
        svg.setAttribute('viewBox', '0 0 24 24'); svg.setAttribute('aria-hidden', 'true'); svg.setAttribute('focusable', 'false');
        const shape = document.createElementNS('http://www.w3.org/2000/svg', 'path'); shape.setAttribute('d', path); svg.append(shape); return svg;
    }
    function recordUrl(value) {
        try { const url = new URL(value, location.origin); return url.origin === location.origin && url.pathname.startsWith('/Dashboard/') ? url.href : null; }
        catch { return null; }
    }
    function focusReadAction(list, id, index, preview) {
        const rows = [...list.querySelectorAll('[data-notification-id]')];
        const next = rows.find(x => x.dataset.notificationId === id) || rows[Math.min(index, rows.length - 1)];
        (next?.querySelector('.notification-read') || (preview ? root.querySelector('[data-notification-tab="unread"]') : document.querySelector('[data-notification-filters] button')))?.focus({ preventScroll: true });
    }
    function render(list, items, preview = false) {
        const focused = list.contains(document.activeElement) ? document.activeElement?.closest('[data-notification-id]') : null;
        const oldIndex = focused ? [...list.children].indexOf(focused) : -1;
        list.replaceChildren();
        if (!items.length) {
            const empty = node('div', '', 'notification-empty');
            empty.append(icon('m5 12 4 4L19 6'), node('strong', t('You’re all caught up')), node('p', preview ? t('No notifications in this view. Your full inbox is one click away.') : t('No notifications match this view. Try another filter.')));
            list.append(empty);
        }
        for (const item of preview ? items.slice(0, 5) : items) {
            const row = node('article', '', 'notification-item' + (!item.read ? ' is-unread' : ''));
            row.dataset.notificationId = String(item.id);
            const url = recordUrl(item.url), link = node(url ? 'a' : 'div', '', 'notification-record');
            if (url) {
                link.href = url;
                if (item.category === 'communications') {
                    link.dataset.announcementPreviewLink = '';
                    link.setAttribute('aria-haspopup', 'dialog');
                }
            }
            const symbol = node('span', '', 'notification-symbol'); symbol.append(icon(iconPaths[item.category] || iconPaths.general));
            const main = node('div', '', 'notification-copy');
            if (!item.read) main.append(node('span', t('Unread.') + ' ', 'sr-only'));
            main.append(node('h3', item.title), node('p', item.summary));
            const meta = node('div', '', 'notification-meta');
            const category = node('span', (preview ? '' : item.company + ' · ') + (categoryNames[item.category] || t('General')));
            category.title = item.company;
            const date = new Date(item.createdAt), time = node('time', relativeTime(date));
            if (!Number.isNaN(date.getTime())) { time.dateTime = date.toISOString(); time.title = date.toLocaleString(); }
            meta.append(category, time); main.append(meta);
            if (item.actionRequired || item.resolved) main.append(node('span', item.actionRequired ? t('Action required') : t('Resolved'), 'notification-task' + (item.resolved ? ' is-resolved' : '')));
            // Opening is intentionally a read-only GET. Mark-read is a separate action.
            link.append(symbol, main);
            const read = node('button', '', 'notification-read'); read.type = 'button';
            const label = item.read ? t('Mark unread') : t('Mark read'); read.title = label; read.setAttribute('aria-label', label + ': ' + item.title);
            read.append(icon(item.read ? 'M4 6h16v14H4zM4 7l8 6 8-6M17 3h4v4' : 'm5 12 4 4L19 6'));
            read.addEventListener('click', async () => {
                const hadFocus = document.activeElement === read, index = [...list.children].indexOf(row);
                read.disabled = true;
                try {
                    await request('Read', { id: item.id, read: !item.read }, true); await refresh();
                    // Disabling a focused button can move browser focus to body before the response.
                    // Restore a nearby action after removal from Unread, but never pull focus out of Help.
                    if (hadFocus && list.isConnected && (document.activeElement === read || document.activeElement === document.body)
                        && (!preview || toggle.getAttribute('aria-expanded') === 'true')) focusReadAction(list, String(item.id), index, preview);
                }
                catch { read.title = t('Could not update. Try again.'); read.setAttribute('aria-label', t('Retry {0}', label.toLowerCase()) + ': ' + item.title); statusFor(list).textContent = t('Could not update this notification. Please try again.'); }
                finally { read.disabled = false; }
            }); row.append(link, read); list.append(row);
        }
        if (oldIndex >= 0) {
            focusReadAction(list, focused.dataset.notificationId, oldIndex, preview);
        }
    }
    function statusFor(list) { return list.closest('[data-notification-centre]')?.querySelector('[data-notification-centre-status]') || root.querySelector('[data-notification-status]'); }
    function formatAnnouncementDates(scope) {
        for (const time of scope.querySelectorAll('[data-dashboard-announcement-date]')) {
            const date = new Date(time.dateTime);
            if (Number.isNaN(date.getTime())) continue;
            const days = Math.floor(Math.max(0, Date.now() - date.getTime()) / 86400000);
            time.textContent = days >= 7 ? t('{0} days ago', days) : relativeTime(date);
            time.title = date.toLocaleString(document.documentElement.lang || undefined, {
                dateStyle: 'long', timeStyle: 'short'
            });
        }
    }
    let announcementRequest = 0;
    async function refreshAnnouncementPanel() {
        const recent = document.querySelector('[data-dashboard-announcement-slot="recent"]');
        if (!recent) return;
        const tabContent = recent.hasAttribute('data-announcement-tab-content');
        const query = new URLSearchParams({ handler: 'AnnouncementPanel', tabContent: String(tabContent) });
        if (tabContent) {
            formatAnnouncementDates(recent);
            recent.setAttribute('aria-busy', 'true');
        }
        for (const id of (recent.dataset.featuredAnnouncements || '').split(',').filter(Boolean))
            query.append('featured', id);
        const currentRequest = ++announcementRequest;
        try {
            const response = await fetch(endpoint + '?' + query, {
                credentials: 'same-origin', cache: 'no-store', headers: { Accept: 'text/html' }
            });
            if (!response.ok || response.redirected || !response.headers.get('content-type')?.includes('text/html')) return;
            const html = await response.text();
            if (currentRequest !== announcementRequest || !recent.isConnected) return;
            const next = new DOMParser().parseFromString(html, 'text/html');
            if (tabContent) formatAnnouncementDates(next);
            for (const slot of document.querySelectorAll('[data-dashboard-announcement-slot]')) {
                const update = next.querySelector(`[data-announcement-update="${slot.dataset.dashboardAnnouncementSlot}"]`);
                if (!update || slot.contains(document.activeElement)) continue;
                const incoming = [...update.children];
                const existing = [...slot.children];
                if (incoming.length !== existing.length || incoming.some((child, index) => !child.isEqualNode(existing[index])))
                    slot.replaceChildren(...incoming);
            }
        } catch {
            // Preserve the visible announcements and retry on the next inbox refresh.
        } finally {
            if (tabContent && currentRequest === announcementRequest) recent.removeAttribute('aria-busy');
        }
    }
    async function refresh() {
        void refreshAnnouncementPanel();
        const current = ++seq;
        try {
            const isOpen = toggle.getAttribute('aria-expanded') === 'true';
            const data = !isOpen ? await request('Count') : await request('Inbox', { read: tab === 'unread' ? 'unread' : '', size: 5 });
            if (current !== seq) return;
            const count = root.querySelector('[data-notification-count]'); count.hidden = data.unreadCount === 0; count.textContent = data.unreadCount > 99 ? '99+' : String(data.unreadCount);
            toggle.setAttribute('aria-label', t('Notifications, {0} unread', data.unreadCount));
            root.querySelector('[data-notification-status]').textContent = '';
            if (isOpen) render(root.querySelector('[data-notification-list]'), data.items, true);
            latestUnread = data.unreadCount;
            for (const button of document.querySelectorAll('[data-notification-read-all]')) button.disabled = latestUnread === 0;
            await refreshCentre();
        } catch {
            if (current !== seq) return;
            root.querySelector('[data-notification-count]').hidden = true;
            toggle.setAttribute('aria-label', t('Notifications unavailable'));
            root.querySelector('[data-notification-list]').replaceChildren();
            root.querySelector('[data-notification-status]').textContent = t('Notifications are temporarily unavailable. They will retry automatically.');
        }
    }
    async function refreshCentre() {
        const centre = document.querySelector('[data-notification-centre]'); if (!centre) return;
        if (!centre.querySelector('[data-notification-centre-list]').hasChildNodes()) centre.querySelector('[data-notification-centre-status]').textContent = t('Loading notifications…');
        const current = ++centreSeq;
        const filters = Object.fromEntries(new FormData(centre.querySelector('[data-notification-filters]')));
        try {
            const data = await request('Inbox', { ...filters, page, size: 20 });
            if (current !== centreSeq || !centre.isConnected) return;
            page = data.page; pages = data.pages;
            render(centre.querySelector('[data-notification-centre-list]'), data.items);
            centre.querySelector('[data-notification-pages]').textContent = t('Page {0} of {1} · {2} notifications', page, pages, data.total);
            centre.querySelector('[data-notification-previous]').disabled = page <= 1;
            centre.querySelector('[data-notification-next]').disabled = page >= pages;
            centre.querySelector('[data-notification-centre-status]').textContent = t('Reading a notification does not complete its task.');
        } catch { if (current !== centreSeq || !centre.isConnected) return; centre.querySelector('[data-notification-centre-list]').replaceChildren(); centre.querySelector('[data-notification-centre-status]').textContent = t('Could not load notifications. Please try again.'); }
    }
    function attachCentre() {
        const centre = document.querySelector('[data-notification-centre]');
        if (!centre || centre.dataset.bound) return; centre.dataset.bound = 'true'; page = 1;
        centre.querySelector('[data-notification-filters]').addEventListener('submit', event => { event.preventDefault(); page = 1; refreshCentre(); });
        centre.querySelector('[data-notification-previous]').addEventListener('click', () => { page = Math.max(1, page - 1); refreshCentre(); });
        centre.querySelector('[data-notification-next]').addEventListener('click', () => { page = Math.min(pages, page + 1); refreshCentre(); });
        for (const form of centre.querySelectorAll('[data-notification-preference]')) form.addEventListener('submit', async event => {
            event.preventDefault(); const status = form.querySelector('[role=status]'); const button = form.querySelector('button'); button.disabled = true;
            try { await request('Preference', Object.fromEntries(new FormData(form)), true); status.textContent = t('Saved'); refresh(); }
            catch { status.textContent = t('Could not save. Please retry.'); } finally { button.disabled = false; }
        });
        const delivery = centre.querySelector('[data-notification-delivery]');
        async function deliveryStatus() {
            const status = delivery.querySelector('[data-notification-delivery-status]');
            try {
                const data = await request('Delivery');
                status.textContent = data.deliveries.map(x => x.status + ': ' + x.count + (x.errorCode ? ' (' + x.errorCode + ')' : '')).join(' · ') || t('No email deliveries yet.');
                if (data.isSystem) status.textContent += ' · ' + t('Routing failures: {0}', data.routingFailures) + ' · ' + t('Events without eligible recipients: {0}', data.unroutedEvents);
            } catch { status.textContent = t('Could not check delivery status.'); }
        }
        delivery.addEventListener('toggle', () => { if (delivery.open) deliveryStatus(); });
        delivery.querySelector('[data-notification-retry]').addEventListener('click', async event => {
            event.currentTarget.disabled = true;
            try { await request('Retry', {}, true); await deliveryStatus(); } catch { delivery.querySelector('p').textContent = t('Could not retry delivery.'); }
            finally { event.currentTarget.disabled = false; }
        });
        refreshCentre();
    }
    function scheduleRefresh() { clearTimeout(debounced); debounced = setTimeout(refresh, 150); }
    document.addEventListener('hrms:panel-open', event => { if (event.detail.id === dropdown.id) refresh(); });
    for (const button of root.querySelectorAll('[data-notification-tab]')) button.addEventListener('click', () => { tab = button.dataset.notificationTab; for (const b of root.querySelectorAll('[data-notification-tab]')) b.setAttribute('aria-pressed', String(b === button)); refresh(); });
    document.addEventListener('click', async event => {
        const button = event.target.closest('[data-notification-read-all]');
        if (button) { button.disabled = true; try { await request('ReadAll', {}, true); await refresh(); } catch { (button.closest('[data-notification-centre]')?.querySelector('[data-notification-centre-status]') || root.querySelector('[data-notification-status]')).textContent = t('Could not mark notifications read.'); } finally { button.disabled = latestUnread === 0; } }
    });
    let announcementPreviewRequest;
    document.addEventListener('click', async event => {
        const opener = event.target.closest('a[data-announcement-preview-link]');
        if (!opener || event.defaultPrevented || event.button !== 0 ||
            event.metaKey || event.ctrlKey || event.shiftKey || event.altKey ||
            typeof HTMLDialogElement.prototype.showModal !== 'function') return;
        const url = new URL(opener.href);
        if (url.origin !== location.origin) return;

        event.preventDefault();
        announcementPreviewRequest?.abort();
        const request = new AbortController();
        announcementPreviewRequest = request;
        const fallbackFocus = root.contains(opener) ? toggle : document.querySelector('#workspace-announcements-tab');
        const currentPage = location.href;
        let dialog;
        try {
            url.searchParams.set('handler', 'Preview');
            const response = await fetch(url, { signal: request.signal, credentials: 'same-origin', cache: 'no-store' });
            if (!response.ok || response.redirected || !response.headers.get('content-type')?.includes('text/html'))
                throw new Error('Preview unavailable');
            const markup = new DOMParser().parseFromString(await response.text(), 'text/html');
            if (request.signal.aborted || currentPage !== location.href) return;
            dialog = markup.querySelector('dialog[data-announcement-preview]');
            if (!dialog) throw new Error('Preview unavailable');

            dialog.addEventListener('close', () => {
                dialog.remove();
                const focusTarget = opener.isConnected && opener.getClientRects().length ? opener : fallbackFocus;
                focusTarget?.focus({ preventScroll: true });
            }, { once: true });
            dialog.querySelector('[data-close-comms]')?.addEventListener('click', () => dialog.close());
            const acknowledgement = dialog.querySelector('form[data-preview-acknowledged]');
            acknowledgement?.addEventListener('submit', async event => {
                event.preventDefault();
                const button = acknowledgement.querySelector('button');
                button.disabled = true;
                const status = acknowledgement.querySelector('[role="status"]') || node('p', '', 'comms-muted');
                status.setAttribute('role', 'status');
                acknowledgement.append(status);
                status.textContent = '';
                try {
                    const response = await fetch(acknowledgement.action, {
                        method: 'POST', credentials: 'same-origin', headers: { Accept: 'application/json' },
                        body: new FormData(acknowledgement)
                    });
                    if (response.status !== 204) throw new Error('Acknowledgement unavailable');
                    button.remove();
                    status.textContent = acknowledgement.dataset.previewAcknowledged;
                    scheduleRefresh();
                } catch {
                    status.textContent = t('Could not save. Please retry.');
                    button.disabled = false;
                }
            });
            document.body.append(dialog);
            dialog.showModal();
        } catch {
            dialog?.remove();
            if (!request.signal.aborted && currentPage === location.href) {
                const error = node('dialog', '', 'comms-sheet comms-notification-preview');
                error.setAttribute('aria-label', t('Announcements'));
                const close = node('button', t('Close'), 'dashboard-button company-cancel-button');
                close.type = 'button';
                close.addEventListener('click', () => error.close());
                error.append(node('p', t('Could not load notifications. Please try again.')), close);
                error.addEventListener('close', () => {
                    error.remove();
                    (opener.isConnected ? opener : fallbackFocus)?.focus({ preventScroll: true });
                }, { once: true });
                document.body.append(error);
                error.showModal();
            }
            return;
        }

        try {
            url.searchParams.set('handler', 'Read');
            const read = await fetch(url, {
                method: 'POST', credentials: 'same-origin', cache: 'no-store',
                headers: { 'RequestVerificationToken': root.dataset.token }
            });
            if (read.status === 204) scheduleRefresh();
        } catch {
            // Keep the notice open. A future open can retry recording the read.
        }
    });
    document.addEventListener('hrms:page-ready', () => {
        attachCentre();
        void refreshAnnouncementPanel();
    });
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
