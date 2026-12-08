(() => {
    const root = document.querySelector('[data-asset-overview]');
    if (!root || root.dataset.aoReady) return;
    root.dataset.aoReady = 'true';

    const sort = root.querySelector('[data-ao-sort]');
    if (sort) {
        const list = root.querySelector('#ao-category-list');
        const rows = Array.from(list.children);
        sort.hidden = false;
        sort.addEventListener('click', () => {
            const byCount = sort.getAttribute('aria-pressed') !== 'true';
            sort.setAttribute('aria-pressed', String(byCount));
            list.append(...rows.slice().sort((left, right) =>
                (byCount ? Number(right.dataset.aoCategoryCount) - Number(left.dataset.aoCategoryCount) : 0)
                || Number(left.dataset.aoCategoryIndex) - Number(right.dataset.aoCategoryIndex)));
        });
    }

    if (matchMedia('(prefers-reduced-motion: reduce)').matches) return;
    const counts = Array.from(root.querySelectorAll('[data-ao-count]'))
        .map(element => ({ element, target: Number(element.dataset.aoCount), label: element.textContent }))
        .filter(({ target }) => target > 0);
    if (!counts.length) return;
    const number = new Intl.NumberFormat(document.documentElement.lang || undefined);
    const start = performance.now();
    function tick(now) {
        const progress = Math.min((now - start) / 200, 1);
        for (const { element, target, label } of counts) {
            element.textContent = progress === 1
                ? label
                : number.format(Math.round(target * (1 - (1 - progress) ** 3)));
        }
        if (progress < 1 && root.isConnected) requestAnimationFrame(tick);
    }
    requestAnimationFrame(tick);
})();
