(() => {
  if (window.hrmsMenuDetailsReady) return;
  window.hrmsMenuDetailsReady = true;
  let trigger, request;
  const translate = (key, ...args) => typeof window.t === 'function'
    ? window.t(key, ...args)
    : key;
  const panel = document.createElement('dialog');
  panel.id = 'nav-menu-details'; panel.className = 'nav-menu-details';
  panel.setAttribute('aria-labelledby', 'nav-menu-details-title');
  panel.setAttribute('aria-modal', 'true');
  document.body.append(panel);
  const element = (tag, text, className) => { const node = document.createElement(tag); node.textContent = text; if (className) node.className = className; return node; };
  const close = (focus = false) => {
    request?.abort();
    if (panel.open) panel.close();
    trigger?.setAttribute('aria-expanded', 'false');
    if (focus && trigger?.isConnected) trigger.focus();
    trigger = null;
  };
  const position = () => { if (!trigger) return; const r = trigger.getBoundingClientRect(); panel.style.left = `${Math.max(12, Math.min(r.right + 10, innerWidth - panel.offsetWidth - 12))}px`; panel.style.top = `${Math.max(12, Math.min(r.top, innerHeight - panel.offsetHeight - 12))}px`; };
  const openDetails = async button => {
    if (trigger === button && panel.open) { close(true); return; }
    close(); trigger = button; request = new AbortController(); const current = request;
    button.setAttribute('aria-expanded', 'true');
    const title = element('h2', translate('Menu details')); title.id = 'nav-menu-details-title';
    const dismiss = element('button', '', 'nav-menu-details-close'); dismiss.type = 'button'; dismiss.setAttribute('aria-label', translate('Close menu details')); dismiss.addEventListener('click', () => close(true));
    const closeIcon = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
    for (const [name, value] of Object.entries({ width: '16', height: '16', viewBox: '0 0 24 24', fill: 'none', stroke: 'currentColor', 'stroke-width': '1.8', 'stroke-linecap': 'round', 'aria-hidden': 'true', focusable: 'false' })) closeIcon.setAttribute(name, value);
    const closePath = document.createElementNS(closeIcon.namespaceURI, 'path');
    closePath.setAttribute('d', 'M6 6l12 12M18 6 6 18');
    closeIcon.append(closePath); dismiss.append(closeIcon);
    const heading = element('div', '', 'nav-menu-details-heading'); heading.append(element('span', translate('PAGE INFORMATION'), 'nav-menu-details-kicker'), title);
    const icon = element('span', '', 'nav-menu-details-header-icon'); icon.setAttribute('aria-hidden', 'true');
    const moduleIcon = button.closest('.nav-group')?.querySelector('[data-nav-group-icon]')?.content.querySelector('svg');
    if (moduleIcon) {
      icon.append(moduleIcon.cloneNode(true));
    } else {
    const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
    for (const [name, value] of Object.entries({ width: '20', height: '20', viewBox: '0 0 24 24', fill: 'none', stroke: 'currentColor', 'stroke-width': '1.6', 'stroke-linecap': 'round' })) svg.setAttribute(name, value);
    const circle = document.createElementNS(svg.namespaceURI, 'circle'); circle.setAttribute('cx', '12'); circle.setAttribute('cy', '12'); circle.setAttribute('r', '9');
    const path = document.createElementNS(svg.namespaceURI, 'path'); path.setAttribute('d', 'M12 11v6M12 7h.01'); svg.append(circle, path); icon.append(svg);
    }
    const header = element('header', ''); header.append(icon, heading, dismiss);
    const content = element('div', '', 'nav-menu-details-body'); content.setAttribute('aria-busy', 'true');
    const loading = element('div', '', 'nav-menu-details-loading');
    const loadingStatus = element('div', '', 'nav-menu-details-loading-status'); loadingStatus.setAttribute('role', 'status');
    const spinner = element('span', '', 'nav-menu-details-spinner'); spinner.setAttribute('aria-hidden', 'true');
    loadingStatus.append(spinner, element('span', translate('Loading details…')));
    const skeleton = element('div', '', 'nav-menu-details-skeleton'); skeleton.setAttribute('aria-hidden', 'true');
    for (const width of ['short', 'long', 'medium']) skeleton.append(element('span', '', `nav-menu-details-skeleton-line ${width}`));
    const chipSkeleton = element('div', '', 'nav-menu-details-skeleton-chips');
    for (let i = 0; i < 3; i++) chipSkeleton.append(element('span', '', 'nav-menu-details-skeleton-chip'));
    skeleton.append(chipSkeleton); loading.append(loadingStatus, skeleton); content.append(loading);
    panel.replaceChildren(header, content);
    try {
      if (!panel.open) panel.showModal();
    } catch {
      // Keep the panel usable in browsers that do not support modal dialogs.
      if (!panel.open) panel.show();
    }
    dismiss.focus(); position();
    try {
      const url = new URL(button.dataset.menuInfoUrl, location.origin); url.searchParams.set('module', button.dataset.menuInfo);
      const response = await fetch(url, { credentials: 'same-origin', cache: 'no-store', signal: current.signal });
      if (!response.ok || response.redirected) throw new Error('unavailable');
      const data = await response.json(); if (current !== request || !panel.open) return;
      title.textContent = data.title; content.setAttribute('aria-busy', 'false'); content.replaceChildren();
      const section = (label, ...children) => { const block = element('section', '', 'nav-menu-details-section'); block.append(element('h3', label), ...children); content.append(block); return block; };
      const description = data.description?.trim();
      const noGuidance = !description || description === 'No guidance has been added for this page yet.';
      section(translate('About this page'), element('p', noGuidance ? translate('No guidance has been added yet.') : description, noGuidance ? 'nav-menu-details-guidance-empty' : 'nav-menu-details-description'));
      const facts = element('dl', '');
      const globalScope = data.scope.startsWith('Global');
      const scopeRow = element('div', '', 'nav-menu-details-fact');
      const scopeValue = element('dd', '');
      const scopeTitle = element('strong', '', 'nav-menu-details-scope-title');
      const scopeIcon = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
      for (const [name, value] of Object.entries({ width: '15', height: '15', viewBox: '0 0 24 24', fill: 'none', stroke: 'currentColor', 'stroke-width': '1.5', 'stroke-linecap': 'round', 'stroke-linejoin': 'round', 'aria-hidden': 'true' })) scopeIcon.setAttribute(name, value);
      const scopePath = document.createElementNS(scopeIcon.namespaceURI, 'path');
      scopePath.setAttribute('d', globalScope ? 'M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0ZM3 12h18M12 3c5 5 5 13 0 18-5-5-5-13 0-18Z' : 'M5 21V3h14v18M3 21h18M9 7h1M14 7h1M9 11h1M14 11h1M10 21v-6h4v6');
      scopeIcon.append(scopePath);
      scopeTitle.append(scopeIcon, element('span', globalScope ? translate('Global') : translate('Company')));
      scopeValue.append(scopeTitle, element('small', globalScope ? translate('Shared across all companies') : translate('Selected company only'), 'nav-menu-details-scope-detail'));
      scopeRow.append(element('dt', translate('Scope')), scopeValue); facts.append(scopeRow);
      const rows = [[translate('Company'), data.company]];
      const redundantScope = (!globalScope && data.dataScope === 'COMPANY') || (globalScope && data.dataScope === 'ORGANIZATION');
      if (!redundantScope) rows.push([translate('Record scope'), data.dataScope === 'SELF' ? translate('Your own records') : data.dataScope === 'TEAM' ? translate('Your assigned team') : data.dataScope === 'COMPANY' ? translate('Current company') : data.dataScope]);
      for (const [label, value] of rows) { const row = element('div', '', 'nav-menu-details-fact'); row.append(element('dt', label), element('dd', value)); facts.append(row); }
      section(translate('Where it applies'), facts);
      for (const [label, values] of [[translate('Your access'), data.rights], [translate('Additional actions'), data.actions]]) { const chips = element('ul', '', 'nav-menu-details-chips'); for (const value of values) chips.append(element('li', value, 'nav-menu-details-chip')); if (!values.length) chips.append(element('li', translate('None granted'), 'nav-menu-details-empty')); section(label, chips); }
      content.append(element('p', translate('Available actions also depend on the record and its workflow stage.'), 'nav-menu-details-note')); position();
    } catch (error) { if (error.name !== 'AbortError' && current === request) { content.setAttribute('aria-busy', 'false'); content.replaceChildren(element('p', translate('Details are unavailable. Refresh the page to check your current access.'), 'nav-menu-details-note')); position(); } }
  };
  document.addEventListener('click', event => {
    const target = event.target instanceof Element ? event.target : event.target?.parentElement;
    const button = target?.closest('[data-menu-info]');
    if (button) {
      event.preventDefault();
      event.stopPropagation();
      void openDetails(button);
      return;
    }
    if (panel.open && target && !panel.contains(target)) close();
  }, true);
  panel.addEventListener('click', event => {
    if (event.target !== panel) return;
    const rect = panel.getBoundingClientRect();
    if (event.clientX < rect.left || event.clientX > rect.right || event.clientY < rect.top || event.clientY > rect.bottom) close(true);
  });
  document.addEventListener('keydown', event => { if (event.key === 'Escape' && panel.open) { event.preventDefault(); close(true); } });
  window.addEventListener('resize', () => close());
  document.addEventListener('scroll', event => { if (panel.open && !panel.contains(event.target)) close(); }, true);
})();
