(function initializeReportingStructure(viewState) {
    function buildBranches(rows, makeBranch) {
        const byId = new Map(rows.map(row => [row.dataset.personId, row]));
        const parents = new Map();
        const branches = new Map();
        rows.forEach(row => {
            const parent = byId.get(row.dataset.superiorId);
            // Filtered rows and circular links can leave new roots.
            if (!parent || Number(parent.dataset.reportingDepth) >= Number(row.dataset.reportingDepth)) return;
            parents.set(row, parent);
            if (!branches.has(parent)) branches.set(parent, makeBranch(parent));
            branches.get(parent).list.append(row);
        });
        return { parents, branches };
    }

    const minZoom = .25;
    const maxZoom = 2;
    const boundedZoom = value => Math.max(minZoom, Math.min(maxZoom, value));
    function wheelZoom(event, scale, height) {
        if (event.shiftKey || (!event.ctrlKey && Math.abs(event.deltaX) > Math.abs(event.deltaY)) || !event.deltaY) return null;
        const units = event.deltaMode === 1 ? 16 : event.deltaMode === 2 ? height : 1;
        const delta = Math.max(-120, Math.min(120, event.deltaY * units));
        return boundedZoom(scale * Math.exp(-delta * .0025));
    }

    if (typeof module === 'object' && module.exports) {
        module.exports = { buildBranches, wheelZoom };
        return;
    }

    const page = document.querySelector('[data-reporting-workspace]');
    if (!page || page.dataset.ready) return;
    page.dataset.ready = 'true';
    const chartListeners = new AbortController();
    const listenerOptions = { signal: chartListeners.signal };

    const filters = page.querySelector('.reporting-filters');
    const search = filters.elements.namedItem('Search');
    const clearSearch = filters.querySelector('[data-reporting-search-clear]');
    const workspace = page.querySelector('.reporting-workspace');
    const loading = page.querySelector('[data-reporting-loading]');
    function setLoading(active) {
        loading.hidden = !active;
        workspace.setAttribute('aria-busy', String(active));
    }

    filters.addEventListener('submit', () => setLoading(true));
    filters.addEventListener('change', event => {
        if (event.target.matches('select')) filters.requestSubmit();
    });
    search.addEventListener('input', () => { clearSearch.hidden = !search.value; });
    clearSearch.addEventListener('click', () => {
        search.value = '';
        filters.requestSubmit();
    });
    page.querySelectorAll('[data-reporting-view]').forEach(link => link.addEventListener('click', event => {
        if (event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
        if (link.getAttribute('aria-current') === 'page') {
            event.preventDefault();
            return;
        }
        // An input works for both modes even when the reporting-line select has no position option.
        event.preventDefault();
        const view = filters.elements.namedItem('View');
        const mode = document.createElement('input');
        mode.type = 'hidden';
        mode.name = 'View';
        mode.dataset.reportingSelectedView = '';
        mode.value = link.dataset.reportingView;
        view.disabled = true;
        filters.append(mode);
        filters.requestSubmit();
    }));
    page.querySelectorAll('[data-reporting-navigation]').forEach(link => link.addEventListener('click', event => {
        if (!event.metaKey && !event.ctrlKey && !event.shiftKey && !event.altKey) setLoading(true);
    }));
    window.addEventListener('pageshow', () => {
        setLoading(false);
        filters.querySelector('[data-reporting-selected-view]')?.remove();
        const view = filters.elements.namedItem('View');
        if (view) view.disabled = false;
        clearSearch.hidden = !search.value;
    }, listenerOptions);

    const reviewButton = page.querySelector('[data-reporting-review-open]');
    const reviewDialog = page.querySelector('[data-reporting-review-dialog]');
    reviewButton?.addEventListener('click', () => reviewDialog.showModal());
    reviewDialog?.querySelector('[data-reporting-review-close]')?.addEventListener('click', () => reviewDialog.close());
    reviewDialog?.addEventListener('close', () => {
        if (!page.querySelector('[data-reporting-confirmation][open]')) reviewButton.focus({ preventScroll: true });
    });

    const canvas = workspace.querySelector('.reporting-chart-scroll');
    const signalChartReady = () => window.frameElement?.dispatchEvent(new Event('reporting-chart-ready'));
    if (!canvas) {
        if (viewState) {
            viewState.reconnect?.cancel();
            search.focus({ preventScroll: true });
        }
        if (!viewState) signalChartReady();
        return;
    }
    const tree = canvas.querySelector('.reporting-tree');
    const chart = tree || canvas.querySelector('.reporting-position-chart');
    const nodes = [...chart.querySelectorAll('.reporting-node')];
    const nodeById = new Map(nodes.map(node => [node.dataset.personId, node]));
    const rows = tree ? [...tree.children] : [];
    const branchTemplate = page.querySelector('[data-reporting-branch-template]');
    const toggleAll = page.querySelector('[data-reporting-toggle-all]');
    const details = workspace.querySelector('.reporting-details');
    const detailsBody = details.querySelector('[data-reporting-details-body]');
    const detailsClose = details.querySelector('[data-reporting-details-close]');
    const detailsProfile = details.querySelector('[data-reporting-profile-link]');
    const changeSupervisor = details.querySelector('[data-reporting-change-supervisor]');
    const confirmation = page.querySelector('[data-reporting-confirmation]');
    const detailsTemplate = page.querySelector('[data-reporting-details-template]');
    const detailReports = new Map();
    const motion = matchMedia('(prefers-reduced-motion: reduce)');
    const reconnectCopy = page.querySelector('[data-reporting-reconnect-copy]')?.dataset;
    const eligibleOptionNodes = confirmation?.querySelector('[data-eligible-supervisor-options]')?.content.querySelectorAll('option') ?? [];
    const supervisorOptions = new Map([...eligibleOptionNodes].map(option => [option.value, option]));
    let selected;
    let openIssueConfirmation;

    function eligibleIds(node) {
        return (node?.closest('li').dataset.eligibleSupervisors ?? '').split(' ').filter(Boolean);
    }

    function supervisorName(id) {
        return supervisorOptions.get(id)?.dataset.name ?? nodeById.get(id)?.dataset.personName;
    }

    function copy(key, ...values) {
        return reconnectCopy?.[key]?.replace(/\{(\d+)\}/g, (_, index) => values[Number(index)] ?? '') ?? '';
    }

    if (confirmation) {
        const form = confirmation.querySelector('form');
        const supervisorSelect = form.elements.supervisorId;
        const unassign = form.querySelector('[data-confirm-unassignment]');
        const unassignCheckbox = form.elements.unassignConfirmed;
        const noEligible = form.querySelector('[data-no-eligible-supervisors]');
        const dropStatus = page.querySelector('[data-reporting-drop-status]');
        const error = form.querySelector('[data-assignment-error]');
        const warning = form.querySelector('[data-assignment-warning]');
        const save = form.querySelector('[type="submit"]');
        const saveLabel = save.querySelector('[data-reporting-save-label]');
        const savingLabel = save.querySelector('[data-reporting-saving-label]');
        const cancel = form.querySelector('[data-reporting-cancel-assignment]');
        const fieldErrors = [...form.querySelectorAll('[data-assignment-field-error]')];
        let returnFocus;

        function setSaving(active) {
            save.disabled = cancel.disabled = active;
            form.toggleAttribute('data-saving', active);
            form.setAttribute('aria-busy', String(active));
            saveLabel?.setAttribute('aria-hidden', String(active));
            savingLabel?.setAttribute('aria-hidden', String(!active));
        }

        function shakeConfirmation() {
            if (!motion.matches && confirmation.open)
                confirmation.animate({ transform: ['translateX(0)', 'translateX(-5px)', 'translateX(5px)', 'translateX(0)'] }, 200);
        }

        function showFieldErrors(messages = {}) {
            let firstInvalid;
            for (const feedback of fieldErrors) {
                const name = feedback.dataset.assignmentFieldError;
                const control = form.elements.namedItem(name);
                const message = messages[name];
                feedback.textContent = message ?? '';
                feedback.hidden = !message;
                if (message) {
                    control.setAttribute('aria-invalid', 'true');
                    firstInvalid ??= control;
                } else control.removeAttribute('aria-invalid');
            }
            firstInvalid?.focus();
            return Boolean(firstInvalid);
        }

        function openConfirmation(source, supervisor, trigger = source) {
            const person = source.dataset;
            const version = source.closest('li').dataset.assignmentVersion;
            if (!version) return;
            form.reset();
            form.elements.employeeId.value = person.personId;
            form.elements.rowVersion.value = version;
            form.querySelector('[data-assignment-employee]').textContent = `${person.personName} · ${person.personNumber}`;
            form.querySelector('[data-assignment-current]').textContent = person.personManager;
            const issue = form.querySelector('[data-assignment-issue]');
            if (issue) {
                issue.textContent = person.personIssue ?? '';
                issue.hidden = !person.personIssue;
            }
            const eligible = eligibleIds(source);
            supervisorSelect.replaceChildren(new Option(supervisorSelect.dataset.placeholder, ''),
                ...eligible.map(id => supervisorOptions.get(id).cloneNode(true)));
            if (person.superiorId) supervisorSelect.add(new Option(supervisorSelect.dataset.unassigned, 'unassigned'));
            supervisorSelect.value = supervisor?.dataset.personId ?? '';
            noEligible.hidden = eligible.length > 0;
            updateUnassignment();
            error.hidden = true;
            warning.hidden = true;
            showFieldErrors();
            returnFocus = trigger;
            confirmation.showModal();
        }
        openIssueConfirmation = openConfirmation;
        function updateUnassignment() {
            const clearing = supervisorSelect.value === 'unassigned';
            unassign.hidden = !clearing;
            unassignCheckbox.required = clearing;
            unassignCheckbox.disabled = !clearing;
            if (!clearing) unassignCheckbox.checked = false;
        }
        supervisorSelect.addEventListener('change', updateUnassignment);
        changeSupervisor?.addEventListener('click', () => openConfirmation(selected, null, changeSupervisor));
        reviewDialog?.addEventListener('click', event => {
            const link = event.target.closest('[data-reporting-review-employee]');
            if (!link || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey || event.button !== 0) return;
            const node = nodeById.get(link.dataset.reportingReviewEmployee);
            if (!node?.hasAttribute('data-reporting-drag-source')) return;
            event.preventDefault();
            reviewDialog.close();
            showAncestors(node);
            centerNode(node);
            openConfirmation(node, null, reviewButton);
        });
        cancel.addEventListener('click', () => confirmation.close());
        confirmation.addEventListener('cancel', event => {
            if (save.disabled) event.preventDefault();
        });
        confirmation.addEventListener('close', () => returnFocus?.focus({ preventScroll: true }));
        form.addEventListener('change', event => {
            const feedback = fieldErrors.find(item => item.dataset.assignmentFieldError === event.target.name);
            if (!feedback) return;
            feedback.hidden = true;
            feedback.textContent = '';
            event.target.removeAttribute('aria-invalid');
        });
        form.addEventListener('submit', event => {
            event.preventDefault();
            const payload = new FormData(form);
            if (payload.get('supervisorId') === 'unassigned' && payload.has('unassignConfirmed'))
                payload.delete('supervisorId');
            saveAssignment(payload);
        });

        async function saveAssignment(payload, undoStatus) {
            if (save.disabled) return;
            setSaving(true);
            error.hidden = true;
            showFieldErrors();
            let reloadRequested = false;
            try {
                const response = await fetch(form.action, { method: 'POST', body: payload });
                const result = await response.json().catch(() => null);
                if (response.ok && result?.saved) {
                    reloadRequested = true;
                    await refreshChart(payload, result.scheduled);
                    return;
                }
                if (undoStatus) {
                    undoStatus.textContent = result?.message ?? Object.values(result?.fieldErrors ?? {})[0] ?? error.dataset.fallback;
                    return;
                }
                if (result?.fieldErrors && showFieldErrors(result.fieldErrors)) {
                    shakeConfirmation();
                    return;
                }
                if (result?.headcountWarning) {
                    warning.hidden = false;
                    warning.querySelector('input').focus();
                }
                error.textContent = result?.message ?? error.dataset.fallback;
            } catch {
                if (undoStatus) {
                    undoStatus.textContent = error.dataset.fallback;
                    return;
                }
                error.textContent = error.dataset.fallback;
            } finally {
                if (!reloadRequested) setSaving(false);
            }
            error.hidden = false;
            shakeConfirmation();
        }

        if (viewState?.change) {
            const change = viewState.change;
            const toast = page.querySelector('[data-reporting-reconnect-toast]');
            const undo = toast?.querySelector('button');
            const card = nodeById.get(change.employeeId);
            if (undo && card && !change.isUndo && (card.dataset.superiorId || null) === change.destinationId
                && (!change.previousId || eligibleIds(card).includes(change.previousId))) {
                undo.hidden = false;
                undo.addEventListener('click', () => {
                    const version = card?.closest('li').dataset.assignmentVersion;
                    if (!version) return;
                    undo.disabled = true;
                    const payload = new FormData(form);
                    payload.set('employeeId', change.employeeId);
                    payload.set('rowVersion', version);
                    payload.set('effectiveDate', change.date);
                    payload.set('reasonId', change.reason);
                    payload.set('supervisorId', change.previousId || '');
                    payload.set('undoUnassigned', String(!change.previousId));
                    payload.set('reportingUndo', 'true');
                    if (change.acknowledged) payload.set('acknowledgeWarning', 'true');
                    saveAssignment(payload, toast.querySelector('[role="status"]'));
                }, { once: true });
            }
        }

        let drag;
        let target;
        function highlight(node) {
            if (node === target) return;
            target?.removeAttribute('data-reporting-drop-target');
            target = node;
            target?.setAttribute('data-reporting-drop-target', '');
        }
        function dropCandidate(event) {
            const node = document.elementFromPoint(event.clientX, event.clientY)?.closest('.reporting-node');
            return node && tree.contains(node) && drag.eligible.has(node.dataset.personId)
                ? node : null;
        }
        nodes.filter(node => node.closest('li').dataset.assignmentVersion)
            .forEach(node => { node.dataset.reportingDragSource = ''; });
        tree.addEventListener('pointerdown', event => {
            const node = event.target.closest('[data-reporting-drag-source]');
            if (!node || event.button !== 0 || event.pointerType !== 'mouse') return;
            if (dropStatus) dropStatus.textContent = '';
            drag = { node, eligible: new Set(eligibleIds(node)), id: event.pointerId, x: event.clientX, y: event.clientY, active: false };
        });
        window.addEventListener('pointermove', event => {
            if (drag?.id !== event.pointerId) return;
            if (!drag.active) {
                if (!event.buttons) { drag = null; return; }
                if (Math.hypot(event.clientX - drag.x, event.clientY - drag.y) < 5) return;
                drag.node.setPointerCapture(event.pointerId);
                drag.active = true;
                drag.node.setAttribute('data-reporting-dragging', '');
            }
            highlight(dropCandidate(event));
        }, listenerOptions);
        function finishDrag(event) {
            if (drag?.id !== event.pointerId) return;
            const supervisor = drag.active && event.type === 'pointerup' ? dropCandidate(event) : null;
            const source = drag.node;
            const droppedOn = drag.active && event.type === 'pointerup'
                ? document.elementFromPoint(event.clientX, event.clientY)?.closest('.reporting-node') : null;
            if (drag.active) didPan = true;
            drag = null;
            source.removeAttribute('data-reporting-dragging');
            highlight(null);
            if (supervisor) openConfirmation(source, supervisor);
            else if (dropStatus && droppedOn && droppedOn !== source) dropStatus.textContent = dropStatus.dataset.ineligible;
        }
        ['pointerup', 'pointercancel', 'lostpointercapture'].forEach(type => window.addEventListener(type, finishDrag, listenerOptions));
    }

    const { parents, branches } = buildBranches(rows, parent => {
        const list = document.createElement('ul');
        list.className = 'reporting-children';
        const toggle = branchTemplate.content.firstElementChild.cloneNode(true);
        parent.append(toggle, list);
        return { list, toggle, animation: null };
    });
    tree?.classList.add('reporting-org-chart');
    const unassignedRows = rows.filter(row => row.dataset.unassignedLeaf === 'true' && row.parentElement === tree);
    let unassignedGroup;
    if (unassignedRows.length) {
        const roots = [...tree.children].filter(row => !unassignedRows.includes(row));
        if (roots.length) {
            const connected = document.createElement('li');
            connected.className = 'reporting-connected-group';
            const list = document.createElement('ul');
            list.className = 'reporting-connected-roots';
            list.append(...roots);
            connected.append(list);
            tree.append(connected);
        }
        unassignedGroup = document.createElement('li');
        unassignedGroup.className = 'reporting-unassigned-group';
        const heading = document.createElement('h3');
        heading.textContent = `${tree.dataset.unassignedLabel}\u00a0·\u00a0${unassignedRows.length}`;
        const grid = document.createElement('ul');
        grid.className = 'reporting-unassigned-grid';
        for (const row of unassignedRows) {
            const badge = row.querySelector('.reporting-level-label');
            if (badge) badge.textContent = tree.dataset.unassignedBadge;
            grid.append(row);
        }
        unassignedGroup.append(heading, grid);
        tree.append(unassignedGroup);
        tree.classList.add('reporting-grouped-chart');
    }

    async function refreshChart(payload, scheduled) {
        const employeeId = payload.get('employeeId');
        const destinationId = payload.get('supervisorId') || null;
        const source = nodeById.get(employeeId);
        const previousId = source?.dataset.superiorId;
        const reconnect = !scheduled && source && window.hrmsReportingReconnect?.start(page,
            source.closest('.reporting-person'), nodeById.get(previousId)?.closest('.reporting-person'),
            branches.get(rows.find(row => row.dataset.personId === previousId && row.dataset.reportCount === '1'))?.toggle,
            destinationId ? copy('moving', supervisorName(destinationId)) : '',
            nodeById.get(destinationId)?.closest('.reporting-person'));
        try {
            const destinationBranch = branches.get(rows.find(row => row.dataset.personId === destinationId));
            if (reconnect && destinationBranch?.list.inert) setBranch(destinationBranch.list.parentElement, destinationBranch, true);
            confirmation.toggleAttribute('data-reconnect-exit', Boolean(reconnect));
            const [response] = await Promise.all([
                fetch(window.location.href, { cache: 'no-store' }),
                reconnect?.beforeSwap(confirmation)
            ]);
            if (reconnect?.signal.aborted) return;
            if (!response.ok) throw new Error('Reporting chart unavailable');
            const next = new DOMParser().parseFromString(await response.text(), 'text/html');
            const nextRegister = next.querySelector('[data-reporting-workspace] > .reporting-register');
            const register = page.querySelector(':scope > .reporting-register');
            if (!nextRegister || !register) throw new Error('Reporting chart missing');

            const state = {
                employeeId, scale, left: canvas.scrollLeft, top: canvas.scrollTop,
                collapsed: new Set([...branches].filter(([, branch]) => branch.list.inert).map(([row]) => row.dataset.personId)),
                reconnect, before: new Map(nodes.filter(visible).map(node => [node.dataset.personId, node.getBoundingClientRect()])),
                change: !scheduled && source && {
                    employeeId, previousId, destinationId, isUndo: payload.has('reportingUndo'),
                    date: payload.get('effectiveDate'), reason: payload.get('reasonId'),
                    acknowledged: payload.get('acknowledgeWarning') === 'true',
                    message: destinationId ? copy('nowReportsTo', source.dataset.personName, supervisorName(destinationId))
                        : copy('supervisorCleared', source.dataset.personName)
                }
            };
            if (reconnect && destinationId) state.collapsed.delete(destinationId);
            // Keep the printer's existing listeners and live status attached to the same elements.
            for (const selector of ['[data-reporting-print]', '[data-reporting-print-status]']) {
                const current = register.querySelector(selector);
                const replacement = nextRegister.querySelector(selector);
                if (current && replacement) replacement.replaceWith(current);
            }
            const nextConfirmation = next.querySelector('[data-reporting-confirmation]');
            if (nextConfirmation) confirmation.replaceWith(nextConfirmation);
            else confirmation.remove();
            register.replaceWith(nextRegister);
            page.querySelector('[data-reporting-reconnect-toast]')?.remove();
            if (state.change?.message) {
                const toast = document.createElement('div');
                toast.className = 'reporting-reconnect-toast';
                toast.dataset.reportingReconnectToast = '';
                toast.hidden = true;
                const icon = document.createElement('span');
                icon.className = 'reporting-reconnect-toast-icon';
                icon.setAttribute('aria-hidden', 'true');
                icon.textContent = '✓';
                const message = document.createElement('span');
                message.setAttribute('role', 'status');
                const undo = document.createElement('button');
                undo.type = 'button';
                undo.textContent = copy('undo');
                undo.hidden = true;
                toast.append(icon, message, undo);
                nextRegister.querySelector('[data-reporting-assignment-flash]')?.remove();
                nextRegister.querySelector('.reporting-metrics').append(toast);
            }
            chartListeners.abort();
            delete page.dataset.ready;
            initializeReportingStructure(state);
        } catch {
            reconnect?.cancel();
            // The assignment has already been saved. Refresh normally if the chart could not be updated in place.
            window.location.reload();
        }
    }

    const visible = node => !node.closest('[hidden], [inert]');
    function setToggleLabel(row, { toggle, list }, expanded) {
        const name = nodeById.get(row.dataset.personId).dataset.personName;
        const count = list.childElementCount;
        toggle.firstElementChild.textContent = count === 1 ? t('1 report') : t('{0} reports', count);
        toggle.setAttribute('aria-expanded', String(expanded));
        toggle.setAttribute('aria-label', expanded ? t('Collapse reports under {0}', name) : t('Expand reports under {0}', name));
    }
    function updateToggleAll() {
        if (!toggleAll) return;
        toggleAll.hidden = !branches.size;
        const anyOpen = [...branches.values()].some(({ list }) => !list.inert);
        toggleAll.lastElementChild.textContent = anyOpen ? t('Collapse all') : t('Expand all');
    }
    function setBranch(row, branch, expanded, animate = true) {
        const { list } = branch;
        if (list.inert === !expanded) return;
        branch.animation?.cancel();
        list.inert = !expanded;
        if (expanded) list.hidden = false;
        setToggleLabel(row, branch, expanded);
        if (!expanded && selected && list.contains(selected)) closeDetails(false);
        if (animate && !motion.matches && !list.closest('[hidden]')) {
            const keyframes = [{ opacity: .15, transform: 'translateY(-5px)' }, { opacity: 1, transform: 'translateY(0)' }];
            branch.animation = list.animate(expanded ? keyframes : keyframes.reverse(), { duration: 200, easing: 'ease' });
            branch.animation.onfinish = () => {
                list.hidden = list.inert;
                updatePath();
            };
        } else {
            list.hidden = !expanded;
        }
    }
    branches.forEach((branch, row) => {
        if (viewState?.collapsed.has(row.dataset.personId)) setBranch(row, branch, false, false);
        else setToggleLabel(row, branch, true);
    });
    updateToggleAll();

    nodes.forEach(node => {
        const parent = nodeById.get(node.dataset.superiorId);
        if (!parent || parent === node) return;
        if (!detailReports.has(parent)) detailReports.set(parent, []);
        detailReports.get(parent).push(node);
    });

    function updatePath() {
        if (!tree) return;
        tree.toggleAttribute('data-reporting-selection', Boolean(selected));
        tree.querySelectorAll('[data-reporting-path], [data-path-left], [data-path-right]').forEach(element => {
            element.removeAttribute('data-reporting-path');
            element.removeAttribute('data-path-left');
            element.removeAttribute('data-path-right');
        });
        for (let row = selected?.closest('li'); row; row = parents.get(row)) {
            row.setAttribute('data-reporting-path', '');
            const parent = parents.get(row);
            if (!parent) continue;
            const { list } = branches.get(parent);
            list.setAttribute('data-reporting-path', '');
            const origin = list.clientWidth / 2;
            const target = row.offsetLeft + row.offsetWidth / 2;
            const from = Math.min(origin, target);
            const to = Math.max(origin, target);
            for (const child of list.children) {
                const center = child.offsetLeft + child.offsetWidth / 2;
                child.toggleAttribute('data-path-left', child.offsetLeft < to && center > from);
                child.toggleAttribute('data-path-right', center < to && child.offsetLeft + child.offsetWidth > from);
            }
        }
    }

    function fixPhoto(image) {
        image.hidden = true;
    }
    chart.addEventListener('error', event => {
        if (event.target.matches('.reporting-avatar img')) fixPhoto(event.target);
    }, true);
    chart.querySelectorAll('.reporting-avatar img').forEach(image => {
        if (image.complete && !image.naturalWidth) fixPhoto(image);
    });

    function showAncestors(node) {
        for (let parent = parents.get(node.closest('li')); parent; parent = parents.get(parent)) {
            setBranch(parent, branches.get(parent), true, false);
        }
        updateToggleAll();
    }
    function createPersonLink(person, label = person.dataset.personName) {
        const button = document.createElement('button');
        button.type = 'button';
        button.className = 'reporting-person-link';
        button.dataset.reportingSelect = person.dataset.personId;
        button.textContent = label;
        return button;
    }
    function openDetails(node, bringIntoView = false) {
        showAncestors(node);
        selected?.setAttribute('aria-pressed', 'false');
        selected = node;
        selected.setAttribute('aria-pressed', 'true');
        const person = node.dataset;
        const content = detailsTemplate.content.cloneNode(true);
        const field = name => content.querySelector(`[data-detail-${name}]`);
        field('avatar').replaceWith(node.querySelector('.reporting-avatar').cloneNode(true));
        ['name', 'number', 'position', 'department', 'grade'].forEach(name => {
            field(name).textContent = person[`person${name[0].toUpperCase()}${name.slice(1)}`];
        });
        const parent = nodeById.get(person.superiorId);
        if (parent && parent !== node) field('manager').append(createPersonLink(parent, person.personManager));
        else field('manager').textContent = person.personManager;
        field('issue').hidden = !person.personIssue;
        field('issue').textContent = person.personIssue ?? '';
        const reports = detailReports.get(node) ?? [];
        const reportList = field('reports');
        reports.forEach(report => reportList.append(createPersonLink(report, `${report.dataset.personName} · ${report.dataset.personNumber}`)));
        const total = Number(node.closest('li')?.dataset.reportCount ?? reports.length);
        if (!reports.length || total > reports.length) {
            const message = document.createElement('p');
            const missing = total - reports.length;
            message.textContent = missing > 0 ? t('{0} outside this view', missing) : t('No direct reports');
            reportList.append(message);
        }
        detailsBody.replaceChildren(content);
        const avatar = detailsBody.querySelector('img');
        avatar?.addEventListener('error', () => fixPhoto(avatar), { once: true });
        if (avatar?.complete && !avatar.naturalWidth) fixPhoto(avatar);
        detailsBody.scrollTop = 0;
        detailsProfile.hidden = !person.profileUrl;
        if (person.profileUrl) detailsProfile.href = person.profileUrl;
        if (changeSupervisor) changeSupervisor.hidden = !node.hasAttribute('data-reporting-drag-source');
        details.inert = false;
        details.setAttribute('data-open', '');
        updatePath();
        detailsClose.focus({ preventScroll: true });
        if (bringIntoView) centerNode(node);
    }
    function closeDetails(restoreFocus = true) {
        const previous = selected;
        previous?.setAttribute('aria-pressed', 'false');
        selected = undefined;
        details.inert = true;
        details.removeAttribute('data-open');
        updatePath();
        if (restoreFocus) previous?.focus({ preventScroll: true });
    }
    detailsClose.addEventListener('click', () => closeDetails());
    detailsBody.addEventListener('click', event => {
        const destination = event.target.closest('[data-reporting-select]')?.dataset.reportingSelect;
        if (destination) openDetails(nodeById.get(destination), true);
    });
    page.addEventListener('keydown', event => {
        if (event.key === 'Escape' && selected && !confirmation?.open && !reviewDialog?.open) {
            event.preventDefault();
            event.stopPropagation();
            closeDetails();
        }
    });

    chart.addEventListener('click', event => {
        const toggle = event.target.closest('.reporting-toggle');
        const node = event.target.closest('.reporting-node');
        if (node) openDetails(node);
        if (!toggle) return;
        const row = toggle.closest('li');
        const branch = branches.get(row);
        setBranch(row, branch, branch.list.inert);
        updateToggleAll();
    });
    toggleAll?.addEventListener('click', () => {
        const expand = ![...branches.values()].some(({ list }) => !list.inert);
        branches.forEach((branch, row) => setBranch(row, branch, expand, false));
        if (expand && !motion.matches) tree.animate([{ opacity: .35 }, { opacity: 1 }], 200);
        updateToggleAll();
        updatePath();
    });

    chart.addEventListener('keydown', event => {
        const node = event.target.closest('.reporting-node');
        if (!node || !['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight'].includes(event.key)) return;
        const origin = node.getBoundingClientRect();
        const x = origin.left + origin.width / 2;
        const y = origin.top + origin.height / 2;
        const vertical = event.key === 'ArrowUp' || event.key === 'ArrowDown';
        const forward = event.key === 'ArrowDown' || event.key === 'ArrowRight';
        let nearest;
        let distance = Infinity;
        for (const candidate of nodes) {
            if (candidate === node || !visible(candidate)) continue;
            const rect = candidate.getBoundingClientRect();
            const dx = rect.left + rect.width / 2 - x;
            const dy = rect.top + rect.height / 2 - y;
            const along = vertical ? dy : dx;
            if (Math.abs(along) < 2 || (along > 0) !== forward) continue;
            const score = Math.abs(along) + Math.abs(vertical ? dx : dy) * 2;
            if (score >= distance) continue;
            nearest = candidate;
            distance = score;
        }
        if (!nearest) return;
        event.preventDefault();
        nearest.focus({ preventScroll: true });
        centerNode(nearest);
    });

    const zoomOut = workspace.querySelector('[data-reporting-zoom-out]');
    const zoomIn = workspace.querySelector('[data-reporting-zoom-in]');
    const zoomLabel = workspace.querySelector('[data-reporting-zoom-label]');
    let scale = 1;

    function sizeUnassignedGroup() {
        if (!unassignedGroup) return;
        const columns = Math.max(1, Math.min(4, unassignedRows.length, Math.floor((canvas.clientWidth - 48) / (264 * scale))));
        unassignedGroup.style.setProperty('--unassigned-columns', String(columns));
    }
    if (unassignedGroup) {
        sizeUnassignedGroup();
        window.addEventListener('resize', sizeUnassignedGroup, listenerOptions);
    }

    function setZoom(value, x, y) {
        const next = boundedZoom(value);
        if (!Number.isFinite(next) || next === scale) return;
        const bounds = canvas.getBoundingClientRect();
        const before = chart.getBoundingClientRect();
        x ??= bounds.left + canvas.clientWidth / 2;
        y ??= bounds.top + canvas.clientHeight / 2;
        const ratio = next / scale;
        scale = next;
        chart.style.setProperty('--chart-zoom', scale);
        sizeUnassignedGroup();
        const after = chart.getBoundingClientRect();
        canvas.scrollBy(after.left + (x - before.left) * ratio - x, after.top + (y - before.top) * ratio - y);
        zoomLabel.textContent = `${Math.round(scale * 100)}%`;
        zoomOut.disabled = scale <= minZoom;
        zoomIn.disabled = scale >= maxZoom;
        updatePath();
    }
    function centerNode(node) {
        const bounds = canvas.getBoundingClientRect();
        const rect = node.getBoundingClientRect();
        canvas.scrollBy(rect.left + rect.width / 2 - bounds.left - canvas.clientWidth / 2,
            rect.top + rect.height / 2 - bounds.top - canvas.clientHeight / 2);
    }
    function fitChart() {
        const rect = chart.getBoundingClientRect();
        setZoom(Math.min(1, (canvas.clientWidth - 48) * scale / rect.width, (canvas.clientHeight - 100) * scale / rect.height));
        canvas.scrollTo(Math.max(0, (canvas.scrollWidth - canvas.clientWidth) / 2), 0);
    }
    zoomOut.addEventListener('click', () => setZoom(scale - .1));
    zoomIn.addEventListener('click', () => setZoom(scale + .1));
    workspace.querySelector('[data-reporting-fit]').addEventListener('click', fitChart);
    canvas.addEventListener('wheel', event => {
        const next = wheelZoom(event, scale, canvas.clientHeight);
        if (next === null) return;
        event.preventDefault();
        setZoom(next, event.clientX, event.clientY);
    }, { passive: false });

    const pointers = new Map();
    let didPan = false;
    const distance = (a, b) => Math.hypot(a.x - b.x, a.y - b.y);
    canvas.addEventListener('pointerdown', event => {
        if (event.button !== 0 || event.target.closest('.reporting-toggle') || event.target === canvas) return;
        if (event.pointerType === 'mouse' && event.target.closest('[data-reporting-drag-source]')) {
            didPan = false;
            return;
        }
        if (!pointers.size) didPan = false;
        pointers.set(event.pointerId, { x: event.clientX, y: event.clientY, startX: event.clientX, startY: event.clientY });
    });
    canvas.addEventListener('pointermove', event => {
        const previous = pointers.get(event.pointerId);
        if (!previous) return;
        const current = { ...previous, x: event.clientX, y: event.clientY };
        pointers.set(event.pointerId, current);
        const peer = [...pointers.entries()].find(([id]) => id !== event.pointerId)?.[1];
        if (!didPan && !peer && Math.hypot(current.x - current.startX, current.y - current.startY) < 5) return;
        if (!canvas.hasPointerCapture(event.pointerId)) canvas.setPointerCapture(event.pointerId);
        didPan = true;
        canvas.setAttribute('data-panning', '');
        if (peer) {
            const before = distance(previous, peer);
            if (before > 0) setZoom(scale * distance(current, peer) / before, (current.x + peer.x) / 2, (current.y + peer.y) / 2);
            canvas.scrollBy((previous.x - current.x) / 2, (previous.y - current.y) / 2);
        } else {
            canvas.scrollBy(previous.x - current.x, previous.y - current.y);
        }
    });
    function endPointer(event) {
        if (!pointers.delete(event.pointerId) || pointers.size) return;
        canvas.removeAttribute('data-panning');
    }
    ['pointerup', 'pointercancel', 'lostpointercapture'].forEach(type => window.addEventListener(type, endPointer, listenerOptions));
    canvas.addEventListener('click', event => {
        if (!didPan || event.detail === 0) return;
        didPan = false;
        event.stopPropagation();
        event.preventDefault();
    }, true);

    if (!tree) {
        const resize = () => chart.style.setProperty('--position-width', `${Math.max(280, canvas.clientWidth - 34)}px`);
        new ResizeObserver(resize).observe(canvas);
        resize();
    }
    const matches = search.value.trim()
        ? nodes.filter(node => node.closest('li')?.dataset.reportingContext !== 'true')
        : [];
    matches.forEach(node => {
        node.closest('.reporting-person').setAttribute('data-search-match', '');
        showAncestors(node);
    });
    requestAnimationFrame(async () => {
        if (viewState) {
            setZoom(viewState.scale);
            canvas.scrollTo(viewState.left, viewState.top);
            const updatedCard = nodeById.get(viewState.employeeId);
            const moved = updatedCard?.closest('.reporting-person');
            const parent = nodeById.get(viewState.change?.destinationId)?.closest('.reporting-person');
            if (viewState.reconnect && updatedCard) {
                showAncestors(updatedCard);
                const bounds = canvas.getBoundingClientRect();
                const after = updatedCard.getBoundingClientRect();
                if (after.left < bounds.left || after.right > bounds.right || after.top < bounds.top || after.bottom > bounds.bottom)
                    centerNode(updatedCard);
            }
            await viewState.reconnect?.arrive(moved, parent, branches.get(parent?.closest('li'))?.toggle,
                nodes.filter(node => node !== updatedCard && visible(node) && viewState.before.has(node.dataset.personId))
                    .map(node => ({ element: node.closest('.reporting-person'), before: viewState.before.get(node.dataset.personId) })));
            const toast = page.querySelector('[data-reporting-reconnect-toast]');
            if (toast && viewState.change?.message) {
                toast.hidden = false;
                requestAnimationFrame(() => {
                    toast.querySelector('[role="status"]').textContent = viewState.change.message;
                });
                window.setTimeout(() => toast.remove(), 6000);
            }
            (updatedCard && visible(updatedCard) ? updatedCard : canvas).focus({ preventScroll: true });
        } else if (reviewDialog?.dataset.reviewEmployee) {
            const reviewed = nodeById.get(reviewDialog.dataset.reviewEmployee);
            if (reviewed?.hasAttribute('data-reporting-drag-source') && openIssueConfirmation) {
                showAncestors(reviewed);
                centerNode(reviewed);
                openIssueConfirmation(reviewed, null, reviewButton);
            } else if (reviewed) {
                openDetails(reviewed, true);
            }
            const url = new URL(window.location.href);
            url.searchParams.delete('ReviewEmployeeId');
            url.searchParams.delete('reviewEmployeeId');
            history.replaceState(history.state, '', url.href);
        } else if (matches.length) centerNode(matches[0]);
        else {
            const bounds = chart.getBoundingClientRect();
            const fit = Math.min((canvas.clientWidth - 48) / bounds.width, (canvas.clientHeight - 100) / bounds.height);
            if (fit >= .8) fitChart();
            else {
                setZoom(.8);
                canvas.scrollTo(Math.max(0, (canvas.scrollWidth - canvas.clientWidth) / 2), 0);
            }
        }
        if (!viewState) signalChartReady();
    });
})();
