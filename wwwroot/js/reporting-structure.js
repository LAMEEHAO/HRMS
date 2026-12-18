(() => {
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
    });

    const canvas = workspace.querySelector('.reporting-chart-scroll');
    if (!canvas) return;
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
    const assignmentLink = details.querySelector('[data-reporting-assignment-link]');
    const assignmentBase = tree?.dataset.reportingAssignmentUrl;
    const detailsTemplate = page.querySelector('[data-reporting-details-template]');
    const detailReports = new Map();
    const motion = matchMedia('(prefers-reduced-motion: reduce)');
    let selected;

    function assignmentUrl(node, supervisor) {
        const url = new URL(assignmentBase, window.location.href);
        url.searchParams.set('id', node.dataset.personId);
        if (supervisor) url.searchParams.set('proposedSupervisorId', supervisor.dataset.personId);
        return url.href;
    }

    if (assignmentBase) {
        let dragged;
        let target;
        function highlight(node) {
            target?.removeAttribute('data-reporting-drop-target');
            target = node;
            target?.setAttribute('data-reporting-drop-target', '');
        }
        function dropCandidate(event) {
            const node = event.target.closest('.reporting-node');
            return dragged && node && node !== dragged && node.dataset.personId !== dragged.dataset.superiorId ? node : null;
        }
        nodes.forEach(node => { node.draggable = true; });
        tree.addEventListener('dragstart', event => {
            const node = event.target.closest('.reporting-node[draggable="true"]');
            if (!node) return;
            dragged = node;
            event.dataTransfer.effectAllowed = 'move';
            event.dataTransfer.setData('text/plain', node.dataset.personName);
        });
        tree.addEventListener('dragover', event => {
            if (!dragged) return;
            const node = dropCandidate(event);
            if (target !== node) highlight(node);
            if (!node) return;
            event.preventDefault();
            event.dataTransfer.dropEffect = 'move';
        });
        tree.addEventListener('dragleave', event => {
            if (target && !target.contains(event.relatedTarget)) highlight(null);
        });
        tree.addEventListener('drop', event => {
            const node = dropCandidate(event);
            if (!node) return;
            event.preventDefault();
            const destination = assignmentUrl(dragged, node);
            highlight(null);
            dragged = null;
            window.top.location.href = destination;
        });
        tree.addEventListener('dragend', () => {
            highlight(null);
            dragged = null;
        });
    }

    const { parents, branches } = buildBranches(rows, parent => {
        const list = document.createElement('ul');
        list.className = 'reporting-children';
        const toggle = branchTemplate.content.firstElementChild.cloneNode(true);
        parent.append(toggle, list);
        return { list, toggle, animation: null };
    });
    tree?.classList.add('reporting-org-chart');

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
    branches.forEach((branch, row) => setToggleLabel(row, branch, true));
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
        if (assignmentLink && assignmentBase) assignmentLink.href = assignmentUrl(node);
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
        if (event.key === 'Escape' && selected) {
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
        if (event.pointerType === 'mouse' && event.target.closest('.reporting-node[draggable="true"]')) {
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
    ['pointerup', 'pointercancel', 'lostpointercapture'].forEach(type => window.addEventListener(type, endPointer));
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
    requestAnimationFrame(() => {
        if (matches.length) centerNode(matches[0]);
        else {
            const bounds = chart.getBoundingClientRect();
            const fit = Math.min((canvas.clientWidth - 48) / bounds.width, (canvas.clientHeight - 100) / bounds.height);
            if (fit >= .8) fitChart();
            else {
                setZoom(.8);
                canvas.scrollTo(Math.max(0, (canvas.scrollWidth - canvas.clientWidth) / 2), 0);
            }
        }
    });
})();
