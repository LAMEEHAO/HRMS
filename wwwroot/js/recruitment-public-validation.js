(() => {
    const summary = document.querySelector('[data-recruitment-error-summary]');
    if (!summary) return;
    const controls = [...document.querySelectorAll('form input[name], form select[name], form textarea[name]')]
        .filter(control => control.type !== 'hidden');
    const messages = [...document.querySelectorAll('[data-valmsg-for]')];
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)');
    let first;
    for (const link of summary.querySelectorAll('[data-validation-field]')) {
        const name = link.dataset.validationField;
        const control = controls.find(control => control.name === name)
            || controls.find(control => control.name.startsWith(`${name}[`));
        if (!control) continue;
        first ??= control;
        control.classList.add('input-validation-error');
        control.setAttribute('aria-invalid', 'true');
        const section = control.closest('section');
        section?.classList.add('candidate-section-invalid');
        const sectionLink = section?.id ? document.querySelector(`.candidate-nav a[href="#${section.id}"]`) : null;
        sectionLink?.classList.add('candidate-nav-invalid');
        let message = messages.find(message => message.dataset.valmsgFor === name);
        if (!message) {
            message = document.createElement('span');
            message.dataset.valmsgFor = name;
            message.textContent = link.dataset.validationMessage;
            const label = control.closest('label');
            (label || control).insertAdjacentElement('afterend', message);
            messages.push(message);
        }
        if (!message.id) message.id = `${control.id || 'recruitment-field'}-error-${messages.indexOf(message)}`;
        message.classList.add('field-validation-error');
        const descriptions = new Set((control.getAttribute('aria-describedby') || '').split(/\s+/).filter(Boolean));
        descriptions.add(message.id);
        control.setAttribute('aria-describedby', [...descriptions].join(' '));
        link.addEventListener('click', event => {
            event.preventDefault();
            control.focus({ preventScroll: true });
            control.scrollIntoView({ block: 'center', behavior: reduced.matches ? 'auto' : 'smooth' });
        });
    }
    // Put the first field needing attention into view, below the sticky section menu.
    if (first) {
        first.focus({ preventScroll: true });
        first.scrollIntoView({ block: 'center', behavior: 'instant' });
    }
})();
