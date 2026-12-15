(() => {
    const guide = document.querySelector('[data-appraisal-guide]');
    if (!guide || guide.dataset.ready) return;
    guide.dataset.ready = 'true';

    const find = key => guide.querySelector(`[data-${key}]`);
    const output = (key, value) => find(key).textContent = value;
    const number = new Intl.NumberFormat(document.documentElement.lang || undefined, { maximumFractionDigits: 2 });
    const format = value => number.format(value);
    const percent = value => `${format(value)}%`;
    const defaultScores = { individual: 54, tasks: 100, weight: 85 };
    const scores = { ...defaultScores };
    const controls = Object.keys(defaultScores).map(key => ({
        key, range: guide.querySelector(`[data-score-range="${key}"]`), field: guide.querySelector(`[data-score-number="${key}"]`)
    }));
    const renderAppraisal = () => {
        const individualWeight = 100 - scores.weight;
        const individual = scores.individual * individualWeight / 100;
        const tasks = scores.tasks * scores.weight / 100;
        output('final-score', format(individual + tasks));
        find('score-gauge').style.setProperty('--guide-gauge', (individual + tasks) + '%');
        output('individual-share', percent(individualWeight));
        output('task-share', percent(scores.weight));
        controls.forEach(({ key, range }) => {
            range.setAttribute('aria-valuetext', percent(scores[key]));
            range.style.setProperty('--guide-range', scores[key] + '%');
        });
        output('individual-weight', format(individualWeight));
        output('task-weight', format(scores.weight));
        output('individual-points', format(individual));
        output('task-points', format(tasks));
        find('individual-bar').style.width = individual + '%';
        find('task-bar').style.width = tasks + '%';
        output('score-formula', `${format(scores.individual)} × ${percent(individualWeight)} + ${format(scores.tasks)} × ${percent(scores.weight)} = ${format(individual + tasks)}`);
        return individual + tasks;
    };
    controls.forEach(({ key, range, field }) => {
        range.addEventListener('input', () => {
            field.value = range.value;
            scores[key] = range.valueAsNumber;
            renderAppraisal();
        });
        field.addEventListener('input', () => {
            if (!Number.isFinite(field.valueAsNumber)) return;
            scores[key] = Math.max(0, Math.min(100, field.valueAsNumber));
            field.value = scores[key];
            range.value = scores[key];
            renderAppraisal();
        });
        field.addEventListener('blur', () => field.value = scores[key]);
    });
    guide.querySelector('[data-guide-reset="appraisal"]').addEventListener('click', () => {
        Object.assign(scores, defaultScores);
        controls.forEach(({ key, range, field }) => { range.value = field.value = scores[key]; });
        renderAppraisal();
    });

    const branches = find('guide-branches');
    const branchTemplate = find('guide-branch');
    const branchLabel = branchTemplate.content.querySelector('[data-branch-label]').textContent;
    const target = find('kpi-target');
    const count = find('branch-count');
    const add = find('add-branch');
    const validNumber = field => field.validity.valid && Number.isFinite(field.valueAsNumber);
    const paintTrack = (track, rate, threshold) => {
        track.style.setProperty('--guide-rate', (rate ?? 0) + '%');
        track.toggleAttribute('data-invalid', !Number.isFinite(threshold) || threshold < 0 || threshold > 100);
        track.style.setProperty('--guide-target', (Number.isFinite(threshold) ? threshold : 0) + '%');
    };
    const renderKpi = () => {
        let sumActual = 0;
        let sumTotal = 0;
        let valid = validNumber(target);
        const rows = [...branches.children];
        count.textContent = rows.length;
        rows.forEach((row, index) => {
            row.querySelector('[data-branch-label]').textContent = `${branchLabel} ${String.fromCharCode(65 + index)}`;
            const actual = row.querySelector('[data-numerator]');
            const total = row.querySelector('[data-denominator]');
            const comparable = validNumber(actual) && validNumber(total) && actual.valueAsNumber <= total.valueAsNumber;
            valid = valid && comparable;
            if (comparable) {
                sumActual += actual.valueAsNumber;
                sumTotal += total.valueAsNumber;
            }
            actual.setAttribute('aria-invalid', String(!validNumber(actual) || (validNumber(total) && actual.valueAsNumber > total.valueAsNumber)));
            total.setAttribute('aria-invalid', String(!validNumber(total)));
            const branchRate = comparable ? 100 * actual.valueAsNumber / total.valueAsNumber : null;
            row.querySelector('[data-branch-result]').textContent = comparable ? percent(branchRate) : '—';
            row.querySelector('[data-zero-total]').hidden = total.valueAsNumber !== 0;
            paintTrack(row.querySelector('[data-rate-track]'), branchRate, target.valueAsNumber);
            row.querySelector('[data-remove-branch]').disabled = rows.length === 1;
        });
        valid = valid && sumTotal > 0;
        find('guide-validation').hidden = valid;
        target.setAttribute('aria-invalid', String(!validNumber(target)));
        const rate = valid ? 100 * sumActual / sumTotal : null;
        const threshold = target.valueAsNumber;
        const difference = valid ? rate - threshold : null;
        paintTrack(find('kpi-track'), rate, threshold);
        output('kpi-actual', valid ? percent(rate) : '—');
        output('kpi-target-result', validNumber(target) ? percent(threshold) : '—');
        output('kpi-difference', valid ? `${difference > 0 ? '+' : ''}${format(difference)}` : '—');
        output('kpi-attainment', valid && threshold > 0 ? percent(Math.min(100, 100 * rate / threshold)) : '—');
        output('kpi-formula', valid ? `${format(sumActual)} ÷ ${format(sumTotal)} × 100% = ${percent(rate)}` : '—');
        find('kpi-met').hidden = !valid || difference < 0;
        find('kpi-missed').hidden = !valid || difference >= 0;
        add.disabled = rows.length >= 20;
    };
    const addBranch = (actual = 80, total = 100) => {
        const copy = branchTemplate.content.cloneNode(true);
        copy.querySelector('[data-numerator]').value = actual;
        copy.querySelector('[data-denominator]').value = total;
        branches.append(copy);
    };
    const resetKpi = () => {
        target.value = 90;
        branches.replaceChildren();
        addBranch(90); addBranch(80);
        renderKpi();
    };
    target.addEventListener('input', renderKpi);
    branches.addEventListener('input', renderKpi);
    add.addEventListener('click', () => {
        addBranch();
        renderKpi();
        branches.lastElementChild.querySelector('[data-numerator]').focus();
    });
    branches.addEventListener('click', event => {
        const remove = event.target.closest('[data-remove-branch]');
        if (!remove || remove.disabled) return;
        const branch = remove.closest('[data-branch]');
        const next = branch.nextElementSibling ?? branch.previousElementSibling;
        branch.remove();
        renderKpi();
        next.querySelector('[data-numerator]').focus();
    });
    guide.querySelector('[data-guide-reset="corporate"]').addEventListener('click', resetKpi);
    const initialScore = renderAppraisal();
    resetKpi();

    const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
    const gauge = find('score-gauge');
    const animatedScore = find('score-animation');
    if (!reducedMotion.matches) {
        const start = performance.now();
        gauge.classList.add('is-counting');
        animatedScore.hidden = false;
        const animateScore = now => {
            const progress = Math.min((now - start) / 240, 1);
            animatedScore.textContent = format(initialScore * (1 - (1 - progress) ** 3));
            if (progress < 1 && guide.isConnected) requestAnimationFrame(animateScore);
            else {
                gauge.classList.remove('is-counting');
                animatedScore.hidden = true;
            }
        };
        requestAnimationFrame(animateScore);
    }

    find('copy-formula').addEventListener('click', async event => {
        const button = event.currentTarget;
        const formula = find('score-formula');
        try {
            await navigator.clipboard.writeText(formula.textContent);
            window.hrmsToast?.copyFeedback(button, true, guide.dataset.copySuccess);
        } catch {
            const selection = window.getSelection();
            if (!selection) {
                window.hrmsToast?.copyFeedback(button, false, guide.dataset.copyError);
                return;
            }
            const range = document.createRange();
            range.selectNodeContents(formula);
            selection.removeAllRanges();
            selection.addRange(range);
            window.hrmsToast?.copyFeedback(button, false, guide.dataset.copySelected);
        }
    });

    const rollups = guide.querySelector('.guide-rollups');
    rollups.addEventListener('toggle', () =>
        rollups.querySelector('summary').setAttribute('aria-expanded', String(rollups.open)));

    const nav = find('guide-nav');
    const links = [...nav.querySelectorAll('[data-guide-anchor]')];
    const sections = links.map(link => document.getElementById(link.hash.slice(1)));
    const scroller = guide.closest('.dashboard-main') ?? document.scrollingElement;
    const events = new AbortController();
    let frame = 0;
    const intersecting = new Set();
    const updateAnchor = () => {
        frame = 0;
        const edge = nav.getBoundingClientRect().bottom + 26;
        const atBottom = scroller.scrollTop > 0
            && scroller.scrollHeight - scroller.clientHeight - scroller.scrollTop < 3;
        const nearest = sections.reduce((match, section, index) => {
            if (!intersecting.has(section)) return match;
            const distance = Math.abs(section.getBoundingClientRect().top - edge);
            return distance < match.distance ? { index, distance } : match;
        }, { index: -1, distance: Infinity });
        const active = atBottom ? sections.length - 1 : nearest.index >= 0 ? nearest.index :
            Math.max(0, sections.findLastIndex(section => section.getBoundingClientRect().top <= edge));
        links.forEach((link, index) => {
            if (index === active) link.setAttribute('aria-current', 'location');
            else link.removeAttribute('aria-current');
        });
        nav.style.setProperty('--guide-indicator-left', links[active].offsetLeft + 'px');
        nav.style.setProperty('--guide-indicator-width', links[active].offsetWidth + 'px');
    };
    const scheduleAnchor = () => {
        if (!frame) frame = requestAnimationFrame(updateAnchor);
    };
    const observer = new IntersectionObserver(entries => {
        entries.forEach(entry => {
            if (entry.isIntersecting) intersecting.add(entry.target);
            else intersecting.delete(entry.target);
        });
        scheduleAnchor();
    }, { root: scroller === document.scrollingElement ? null : scroller, rootMargin: "-30% 0px -60% 0px" });
    sections.forEach(section => observer.observe(section));
    scroller.addEventListener('scroll', scheduleAnchor, { passive: true, signal: events.signal });
    window.addEventListener('scroll', scheduleAnchor, { passive: true, signal: events.signal });
    window.addEventListener('resize', scheduleAnchor, { signal: events.signal });
    document.addEventListener('hrms:page-ready', () => {
        if (!guide.isConnected) {
            observer.disconnect();
            events.abort();
            cancelAnimationFrame(frame);
        }
    }, { signal: events.signal });
    links.forEach((link, index) => link.addEventListener('click', event => {
        if (event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return;
        event.preventDefault();
        history.replaceState(history.state, '', link.hash);
        sections[index].querySelector('h2').focus({ preventScroll: true });
        sections[index].scrollIntoView({ behavior: reducedMotion.matches ? 'instant' : 'smooth', block: 'start' });
    }));
    updateAnchor();
})();
