document.querySelectorAll('[data-nav-group-code="MY_SPACE"], [data-nav-group-code="MY_TEAM"]').forEach(group => {
    const team = group.dataset.navGroupCode === 'MY_TEAM';
    const storageNamespace = team ? 'my-team' : 'my-space';
    const submenu = group?.querySelector('.nav-submenu');
    if (!submenu || submenu.hasAttribute('data-my-space-navigation')) return;

    const translate = (key, value) => typeof window.t === 'function' ? window.t(key, value) : key.replace('{0}', value ?? '');
    const sections = team ? [
        ['People', ['team-employee-list', 'team-employment-information', 'team-contact-information', 'team-assignment-history']],
        ['Time and requests', ['team-leave']],
        ['Performance', ['team-appraisals', 'team-scorecards', 'review-subordinates', 'team-tasks']],
        ['Learning', ['team-training']],
        ['Assets', ['team-assets']]
    ] : [
        ['Personal', ['my-profile', 'my-companies', 'my-assets']],
        ['Time & Pay', ['my-leave', 'company-calendar', 'my-payroll', 'my-payslip', 'allowance-deductions', 'my-allowance-deduction', 'allowance-deduction', 'overtime-claim', 'my-claims']],
        ['Growth', ['my-appraisal', 'my-tasks', 'my-training', 'course-catalogue']],
        ['Work & Approvals', ['my-interviews', 'assigned-peer-reviews', 'assigned-360-reviews', 'my-approval', 'claim-approval', 'leave-approval', 'claims-approval', 'claims-approvals']]
    ];
    const legacySection = new Map(team ? [
        ['people', 0], ['time and requests', 1], ['performance', 2], ['learning', 3], ['assets', 4]
    ] : [
        ['profile and documents', 0], ['assets', 0], ['time and pay', 1],
        ['performance', 2], ['learning', 2], ['assigned work', 3], ['approvals', 3]
    ]);
    const pages = new Map();
    const grouped = sections.map(() => []);
    let fallback = 0;
    [...submenu.children].forEach(row => {
        if (row.matches('[data-my-space-section], .nav-subheading')) {
            const heading = row.dataset.mySpaceSection ?? row.textContent;
            fallback = legacySection.get(heading.trim().toLowerCase()) ?? fallback;
            return;
        }
        const link = row.matches('a[href]') ? row : row.querySelector('a[href]');
        if (!link) return;
        const route = link.pathname.replace(/\/$/, '');
        const key = link.dataset.mySpacePage || route.match(/\/module\/([^/]+)$/i)?.[1].toLowerCase() || route;
        const index = sections.findIndex(([, slugs]) => slugs.includes(key));
        const title = link.querySelector('span')?.textContent.trim() || link.textContent.trim();
        const entry = { key, title, row, link, button: null };
        grouped[index < 0 ? fallback : index].push(entry);
        if (!pages.has(key)) pages.set(key, entry);
    });
    if (!pages.size) return;

    const element = (tag, className, text) => {
        const node = document.createElement(tag);
        node.className = className;
        if (text) node.textContent = text;
        return node;
    };
    const icon = name => {
        const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
        svg.setAttribute('viewBox', '0 0 24 24');
        svg.setAttribute('aria-hidden', 'true');
        const path = document.createElementNS(svg.namespaceURI, 'path');
        path.setAttribute('d', name === 'star'
            ? 'm12 3 2.75 5.57 6.15.89-4.45 4.34 1.05 6.12L12 17.03l-5.5 2.89 1.05-6.12L3.1 9.46l6.15-.89z'
            : 'm9 5 7 7-7 7');
        svg.append(path);
        return svg;
    };

    const readPinPreferences = userId => {
        const key = userId ? `hq-hrms-${storageNamespace}-pins-v1:${userId}` : null;
        let saved;
        try {
            if (key) {
                const value = JSON.parse(localStorage.getItem(key));
                if (Array.isArray(value)) saved = [...new Set(value.filter(item => typeof item === 'string'))].slice(0, 4);
            }
        } catch { /* Storage may be disabled. */ }
        return {
            saved,
            write(pins) {
                try { if (key) localStorage.setItem(key, JSON.stringify(pins)); } catch { /* Keep in-memory pins. */ }
            }
        };
    };
    const preferences = readPinPreferences(group.closest('[data-dashboard-shell]')?.dataset.navigationUser);
    const defaults = team ? ['team-employee-list', 'team-leave', 'team-appraisals', 'team-tasks'] :
        ['my-leave', 'my-payslip', 'my-appraisal', 'my-claims'];
    const initial = preferences.saved ?? defaults;
    let pins = [...new Set([...initial.filter(key => pages.has(key)), ...defaults.filter(key => pages.has(key))])]
        .slice(0, initial.length);
    const quick = element('section', 'my-space-quick');
    const quickList = element('div', 'my-space-pins');
    quick.append(element('span', 'my-space-label', translate('Quick access')), quickList);
    const allPages = element('div', 'my-space-all');
    const groups = element('div', 'my-space-groups');
    const sidebar = group.closest('[data-sidebar-navigation]');
    allPages.append(element('span', 'my-space-label', translate('All pages')), groups);
    const accordion = [];
    let searching = false;
    const setOpen = groupToOpen => {
        accordion.forEach(item => {
            const open = item === groupToOpen;
            item.button.setAttribute('aria-expanded', String(open));
            item.body.inert = !open;
            item.wrapper.classList.toggle('my-space-open', open);
        });
    };
    const renderPins = () => {
        quickList.replaceChildren(...pins.map(key => {
            const entry = pages.get(key);
            const link = element('a', 'my-space-pin-link');
            link.href = entry.link.href;
            link.dataset.mySpacePinLink = key;
            link.append(icon('star'), element('span', '', entry.title));
            if (entry.link.classList.contains('active')) {
                link.classList.add('active');
                link.setAttribute('aria-current', 'page');
            }
            return link;
        }));
        quick.hidden = searching || pins.length === 0;
        grouped.flat().forEach(entry => {
            const pinned = pins.includes(entry.key);
            const label = translate(pinned ? 'Unpin {0}' : 'Pin {0}', entry.title);
            entry.button.setAttribute('aria-label', label);
            entry.button.setAttribute('aria-pressed', String(pinned));
            entry.button.title = label;
        });
    };

    grouped.forEach((entries, index) => {
        if (!entries.length) return;
        entries.sort((left, right) => {
            const order = sections[index][1];
            const rank = entry => order.includes(entry.key) ? order.indexOf(entry.key) : order.length;
            return rank(left) - rank(right);
        });
        const wrapper = element('div', 'my-space-group');
        const collapsible = team || entries.length > 1;
        const body = element('div', collapsible ? 'my-space-group-links' : 'my-space-single');
        if (collapsible) {
            const button = element('button', 'my-space-group-toggle', translate(sections[index][0]));
            button.type = 'button';
            button.append(icon('chevron'));
            button.setAttribute('aria-expanded', 'false');
            body.id = `${storageNamespace}-section-${index}`;
            body.setAttribute('aria-labelledby', `${storageNamespace}-toggle-${index}`);
            button.id = `${storageNamespace}-toggle-${index}`;
            button.setAttribute('aria-controls', body.id);
            const motion = element('div', 'my-space-group-motion');
            motion.append(body);
            wrapper.append(button, motion);
            body.inert = true;
            const item = { wrapper, button, body };
            accordion.push(item);
            button.addEventListener('click', () => setOpen(button.getAttribute('aria-expanded') === 'true' ? null : item));
        } else wrapper.append(body);
        entries.forEach(entry => {
            const { row, link, key } = entry;
            row.classList.add('my-space-page-row');
            const pin = element('button', 'my-space-pin-button');
            pin.type = 'button';
            pin.append(icon('star'));
            pin.addEventListener('click', () => {
                pins = pins.includes(key) ? pins.filter(item => item !== key) : [...pins, key].slice(-4);
                preferences.write(pins);
                renderPins();
            });
            entry.button = pin;
            if (row === link) {
                const holder = element('div', 'my-space-page-row');
                if (link.dataset.navSearch) {
                    holder.dataset.navSearch = link.dataset.navSearch;
                    delete link.dataset.navSearch;
                }
                row.classList.remove('my-space-page-row');
                holder.append(link, pin);
                body.append(holder);
            } else {
                row.append(pin);
                body.append(row);
            }
        });
        groups.append(wrapper);
    });

    submenu.dataset.mySpaceNavigation = '';
    submenu.replaceChildren(quick, allPages);
    const syncRoute = () => {
        const active = submenu.querySelector('.my-space-page-row a.active');
        setOpen(accordion.find(item => item.body.contains(active)));
        renderPins();
        if (active) {
            const reveal = () => {
                if (!active.classList.contains('active') || active.closest('[inert]')) return;
                if (!sidebar) return;
                const bounds = sidebar.getBoundingClientRect();
                const link = active.getBoundingClientRect();
                if (link.top < bounds.top) sidebar.scrollTop -= bounds.top - link.top;
                else if (link.bottom > bounds.bottom) sidebar.scrollTop += link.bottom - bounds.bottom;
            };
            reveal();
            if (!matchMedia('(prefers-reduced-motion: reduce)').matches) setTimeout(reveal, 180);
        }
    };
    group.addEventListener('my-space:route', syncRoute);
    group.addEventListener('my-space:filter', event => {
        searching = Boolean(event.detail.query);
        groups.querySelectorAll('.my-space-group').forEach(item => {
            item.hidden = !item.querySelector('.my-space-page-row:not([hidden])');
        });
        quick.hidden = searching || pins.length === 0;
        if (searching) setOpen(accordion.find(item => !item.wrapper.hidden));
        else syncRoute();
    });
    syncRoute();
});
