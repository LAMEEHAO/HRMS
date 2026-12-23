(() => {
    const svgNamespace = 'http://www.w3.org/2000/svg';
    let active;

    function animation(element, frames, options, signal) {
        if (!element || signal.aborted) return Promise.resolve();
        const effect = element.animate(frames, { ...options, fill: 'both' });
        const cancel = () => effect.cancel();
        signal.addEventListener('abort', cancel, { once: true });
        return effect.finished.catch(() => {}).finally(() => {
            signal.removeEventListener('abort', cancel);
            effect.cancel();
        });
    }

    function connector(layer, card, draw, signal) {
        const row = card?.closest('li');
        const branch = row?.parentElement;
        if (!branch?.classList.contains('reporting-children')) return Promise.resolve();
        const child = card.getBoundingClientRect();
        const junction = row.getBoundingClientRect().top;
        const center = bounds => bounds.left + bounds.width / 2;
        const x = center(child);
        const previous = row.previousElementSibling;
        const next = row.nextElementSibling;
        // Siblings already share the branch. Draw only the part added for this report.
        const neighbor = previous && next ? null : previous ?? next;
        const route = neighbor
            ? `M ${center(neighbor.getBoundingClientRect())} ${junction} H ${x} V ${child.top}`
            : `M ${x} ${previous ? junction : branch.getBoundingClientRect().top} V ${child.top}`;
        row.setAttribute('data-reconnect-link', '');
        signal.addEventListener('abort', () => row.removeAttribute('data-reconnect-link'), { once: true });
        const svg = document.createElementNS(svgNamespace, 'svg');
        const path = document.createElementNS(svgNamespace, 'path');
        path.setAttribute('d', route);
        svg.append(path);
        layer.prepend(svg);
        const length = path.getTotalLength();
        path.style.strokeDasharray = String(length);
        const options = { duration: draw ? 800 : 550, easing: 'cubic-bezier(.65,0,.35,1)' };
        const line = animation(path, { strokeDashoffset: draw ? [length, 0] : [0, length] }, options, signal);
        if (draw) {
            const dot = document.createElement('i');
            dot.className = 'reporting-reconnect-dot';
            dot.style.offsetPath = `path("${route}")`;
            layer.append(dot);
            animation(dot, { offsetDistance: ['0%', '100%'], opacity: [1, 1, 0] }, options, signal);
        }
        return line.finally(() => { if (!draw) svg.remove(); });
    }

    function start(page, card, parent, chip, label, destination) {
        active?.abort();
        const controller = new AbortController();
        active = controller;
        const { signal } = controller;
        const reduced = matchMedia('(prefers-reduced-motion: reduce)').matches;
        const from = card?.getBoundingClientRect();
        const layer = document.createElement('div');
        layer.className = 'reporting-reconnect-layer';
        layer.inert = true;
        const clone = card?.cloneNode(true);
        const tag = document.createElement('span');
        tag.className = 'reporting-moving-tag';
        tag.textContent = label;
        page.setAttribute('data-reconnecting', '');
        window.addEventListener('pagehide', () => controller.abort(), { once: true, signal });
        signal.addEventListener('abort', () => {
            layer.remove();
            card?.removeAttribute('data-reconnect-source');
            if (active === controller) page.removeAttribute('data-reconnecting');
        }, { once: true });

        return {
            signal,
            async beforeSwap(dialog) {
                dialog?.close();
                if (reduced || !clone || !from) return;
                await animation(layer, { opacity: [0, 1] }, { duration: 450 }, signal);
                if (signal.aborted) return;
                // The clone leaves its branch, so carry over its contextual level color.
                clone.style.setProperty('--level-dot', getComputedStyle(card).getPropertyValue('--level-dot'));
                const supervisorLevel = Number(destination?.dataset.reportingLevel);
                if (supervisorLevel > 0) {
                    const newLevel = supervisorLevel + 1;
                    const color = newLevel <= 3 ? `--reporting-level-${newLevel}` : '--reporting-level-other';
                    clone.style.setProperty('--reconnect-target-color', `var(${color})`);
                }
                Object.assign(clone.style, {
                    left: `${from.left}px`, top: `${from.top}px`,
                    width: `${card.offsetWidth}px`, transform: `scale(${from.width / card.offsetWidth})`
                });
                clone.append(tag);
                layer.append(clone);
                page.append(layer);
                card.setAttribute('data-reconnect-source', '');
                await animation(clone, { opacity: [.7, 1] }, { duration: 600 }, signal);
                await Promise.all([
                    connector(layer, card, false, signal),
                    animation(chip, { opacity: [1, 0] }, { duration: 550 }, signal)
                ]);
            },
            async arrive(card, parent, chip, siblings) {
                try {
                    if (!card || signal.aborted) return;
                    if (!reduced && clone?.isConnected) {
                        const to = card.getBoundingClientRect();
                        const zoom = to.width / card.offsetWidth;
                        const options = { duration: 800, easing: 'cubic-bezier(.65,0,.35,1)' };
                        card.setAttribute('data-reconnect-source', '');
                        tag.hidden = true;
                        await Promise.all([
                            animation(clone, { transform: [clone.style.transform,
                                `translate(${to.left - from.left}px,${to.top - from.top}px) scale(${zoom})`] }, options, signal),
                            connector(layer, card, true, signal),
                            ...siblings.map(({ element, before }) => {
                                const after = element.getBoundingClientRect();
                                return animation(element, { transform: [
                                    `translate(${(before.left - after.left) / zoom}px,${(before.top - after.top) / zoom}px)`, 'none'
                                ] }, options, signal);
                            })
                        ]);
                        layer.remove();
                        card.closest('li')?.removeAttribute('data-reconnect-link');
                        card.removeAttribute('data-reconnect-source');
                    }
                    card.setAttribute('data-reconnect-settled', '');
                    await Promise.all([
                        animation(card, { boxShadow: ['0 0 0 3px var(--reporting-success)', '0 0 0 0 transparent'] },
                            { duration: reduced ? 300 : 1000 }, signal),
                        reduced ? null : animation(chip, { transform: ['scale(1)', 'scale(1.25)', 'scale(1)'] }, { duration: 500 }, signal)
                    ]);
                } finally {
                    card?.removeAttribute('data-reconnect-source');
                    card?.removeAttribute('data-reconnect-settled');
                    controller.abort();
                }
            },
            cancel: () => controller.abort()
        };
    }

    window.hrmsReportingReconnect = { start };
})();
