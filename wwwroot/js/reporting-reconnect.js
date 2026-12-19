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

    function connector(layer, parent, child, draw, signal) {
        if (!parent || !child) return Promise.resolve();
        const svg = document.createElementNS(svgNamespace, 'svg');
        const path = document.createElementNS(svgNamespace, 'path');
        const x = parent.left + parent.width / 2;
        const toX = child.left + child.width / 2;
        const elbow = (parent.bottom + child.top) / 2;
        const route = `M ${x} ${parent.bottom} V ${elbow} H ${toX} V ${child.top}`;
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

    function start(page, card, parent, chip, label) {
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
        const parentBounds = parent?.getBoundingClientRect();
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
                    connector(layer, parentBounds, from, false, signal),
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
                            connector(layer, parent?.getBoundingClientRect(), to, true, signal),
                            ...siblings.map(({ element, before }) => {
                                const after = element.getBoundingClientRect();
                                return animation(element, { transform: [
                                    `translate(${(before.left - after.left) / zoom}px,${(before.top - after.top) / zoom}px)`, 'none'
                                ] }, options, signal);
                            })
                        ]);
                        layer.remove();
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
