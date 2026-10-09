(() => {
    // Page scripts also run after the dashboard's smooth navigation. Bind once
    // and always query the current DOM so detached records are not retained.
    if (document.documentElement.dataset.sensitiveDetailsReady) return;
    document.documentElement.dataset.sensitiveDetailsReady = 'true';
    const hide = () => {
        document.querySelectorAll('[data-sensitive-mask]').forEach(node => {
            node.textContent = node.dataset.sensitiveMask;
        });
        document.querySelectorAll('[data-sensitive-hide]').forEach(node => { node.hidden = true; });
        document.querySelectorAll('[data-sensitive-reveal-form]').forEach(node => { node.hidden = false; });
    };
    document.addEventListener('click', event => {
        if (!(event.target instanceof Element)) return;
        if (event.target.closest('[data-sensitive-hide]')) { hide(); return; }
        const link = event.target.closest('a[href]');
        if (!link || link.getAttribute('href').startsWith('#')) return;
        const destination = new URL(link.href, location.href);
        if (destination.pathname !== location.pathname || destination.search !== location.search) hide();
    }, true);
    document.addEventListener('submit', event => {
        if (!event.target.matches('[data-sensitive-reveal-form]')) hide();
    }, true);
    window.addEventListener('pagehide', hide);
    window.addEventListener('popstate', hide);
    window.addEventListener('pageshow', event => { if (event.persisted) hide(); });
})();
