(() => {
    const page = document.querySelector('[data-comms]');
    if (!page) return;

    const open = (dialog) => {
        if (dialog instanceof HTMLDialogElement && !dialog.open) dialog.showModal();
    };

    page.querySelectorAll('dialog[data-close-link]').forEach(dialog => {
        dialog.addEventListener('close', () => {
            if (dialog.dataset.closeLink) history.replaceState(history.state, '', dialog.dataset.closeLink);
        });
    });

    page.addEventListener('click', event => {
        const locked = event.target.closest('[aria-disabled="true"]');
        if (locked) {
            event.preventDefault();
            return;
        }
        const trigger = event.target.closest('[data-open-comms]');
        if (trigger) open(document.getElementById(trigger.dataset.openComms));
        if (event.target.closest('[data-close-comms]')) event.target.closest('dialog')?.close();
    });

    page.querySelectorAll('dialog[data-comms-open="true"], dialog[data-close-link]').forEach(open);
    page.querySelectorAll('[data-comms-auto]').forEach(element => {
        element.addEventListener('change', () => element.form.requestSubmit());
    });

    const confirmation = document.createElement('dialog');
    confirmation.className = 'comms-confirm score-surface';
    confirmation.setAttribute('aria-labelledby', 'comms-confirm-title');
    confirmation.innerHTML = '<form method="dialog"><h2 id="comms-confirm-title">Confirm action</h2><p></p><div class="comms-sheet-actions"><button value="cancel" class="dashboard-button company-cancel-button" autofocus>Cancel</button><button value="confirm" class="dashboard-button company-primary-button">Confirm</button></div></form>';
    page.append(confirmation);
    let approvedButton;
    let pending;
    confirmation.addEventListener('close', () => {
        if (confirmation.returnValue === 'confirm' && pending?.form?.isConnected) {
            approvedButton = pending;
            pending.form.requestSubmit(pending);
            approvedButton = null;
        }
        pending = null;
    });

    page.addEventListener('submit', event => {
        const button = event.submitter;
        if (button?.getAttribute('aria-disabled') === 'true') {
            event.preventDefault();
            return;
        }
        if (!button || button === approvedButton || (!button.hasAttribute('data-confirm-publish') && !button.dataset.confirm)) return;
        event.preventDefault();
        const form = button.form;
        const count = form.querySelector('[data-confirmed-count]')?.value;
        confirmation.querySelector('p').textContent = button.dataset.confirm ?? (
            `${form.querySelector('[data-publish-later]:checked') ? 'Schedule' : 'Publish'} this item for the selected companies? ${count} active employees are in the audience.` +
            (form.dataset.wizard === 'true' ? ' The announcement will also be emailed to eligible employees when it goes live.' : ''));
        pending = button;
        confirmation.returnValue = '';
        open(confirmation);
    });

    page.querySelectorAll('[data-comms-pdf] iframe').forEach(frame => {
        const loaded = () => { frame.previousElementSibling.hidden = true; };
        if (document.readyState === 'complete') loaded();
        else {
            frame.addEventListener('load', loaded, { once: true });
            window.addEventListener('load', loaded, { once: true });
        }
    });

    page.querySelectorAll('[data-comms-editor]').forEach(form => {
        const select = selector => form.querySelector(selector);
        const all = selector => [...form.querySelectorAll(selector)];
        const companies = all('[data-recipient-count]');
        const steps = all('[data-comms-step]');
        const wizard = form.dataset.wizard === 'true';
        const start = select('[data-start-time]');
        const end = select('[data-end-time]');
        const later = select('[data-publish-later]');
        const notice = select('[data-comms-error]');
        let index = 0;

        const update = () => {
            const count = companies.reduce((total, company) => total + (company.checked ? Number(company.dataset.recipientCount) : 0), 0);
            select('[data-confirmed-count]').value = String(count);
            select('[data-recipient-total]').textContent = String(count);
            if (!wizard) return;
            select('[data-start-field]').hidden = !later.checked;
            start.required = later.checked;
            select('[data-timeline-start]').textContent = later.checked ? start.value.replace('T', ' ') || 'Choose a publication time' : 'On publication';
            select('[data-timeline-end]').textContent = end.value.replace('T', ' ') || 'No expiry set';
            select('[data-publish-label]').textContent = later.checked ? 'Schedule' : 'Publish';
            all('[data-render-title]').forEach(label => label.textContent = select('[data-preview-title]').value || 'Announcement title');
            all('[data-render-message]').forEach(label => label.textContent = select('[data-preview-message]').value.slice(0, 180) || 'Announcement summary');
            all('[data-preview-banner]').forEach(banner => banner.dataset.type = select('[data-preview-type]').value);
        };
        const show = (step, focus = false) => {
            index = step;
            steps.forEach((panel, position) => panel.hidden = index !== position);
            all('[data-comms-step-label]').forEach((label, position) => {
                if (position === index) label.setAttribute('aria-current', 'step');
                else label.removeAttribute('aria-current');
                label.dataset.done = String(position < index);
            });
            select('[data-comms-back]').hidden = index === 0;
            select('[data-comms-next]').hidden = index === steps.length - 1;
            all('[data-comms-finish]').forEach(button => button.hidden = index !== steps.length - 1);
            notice.hidden = true;
            if (focus) {
                steps[index].tabIndex = -1;
                steps[index].focus();
            }
        };
        form.addEventListener('input', update);
        form.addEventListener('change', update);
        if (wizard) {
            select('[data-comms-next]').addEventListener('click', () => {
                const invalid = steps[index].querySelector(':invalid');
                if (invalid?.reportValidity) {
                    invalid.reportValidity();
                    return;
                }
                if (index === 1 && !companies.some(company => company.checked)) {
                    notice.textContent = 'Select at least one company.';
                    notice.hidden = false;
                    return;
                }
                show(index + 1, true);
            });
            select('[data-comms-back]').addEventListener('click', () => show(index - 1, true));
            form.addEventListener('invalid', event => {
                const invalidIndex = steps.findIndex(step => step.contains(event.target));
                if (invalidIndex !== -1 && invalidIndex !== index) show(invalidIndex);
            }, true);
            all('[data-template-type]').forEach(button => button.addEventListener('click', () => {
                const title = select('[data-preview-title]');
                const message = select('[data-preview-message]');
                if ((title.value || message.value) &&
                    (title.value !== button.dataset.templateTitle || message.value !== button.dataset.templateMessage) &&
                    !window.confirm('Replace the current title and message with this template?')) return;
                title.value = button.dataset.templateTitle;
                message.value = button.dataset.templateMessage;
                select('[data-preview-type]').value = button.dataset.templateType;
                all('[data-template-type]').forEach(choice => choice.setAttribute('aria-pressed', String(choice === button)));
                update();
            }));
            show(0);
        }

        all('[data-drop-zone]').forEach(zone => {
            const input = zone.querySelector('input[type=file]');
            zone.addEventListener('dragover', event => {
                event.preventDefault();
                zone.classList.add('is-dragging');
            });
            zone.addEventListener('dragleave', () => zone.classList.remove('is-dragging'));
            zone.addEventListener('drop', event => {
                event.preventDefault();
                zone.classList.remove('is-dragging');
                if (!event.dataTransfer?.files.length) return;
                const transfer = new DataTransfer();
                [...event.dataTransfer.files].slice(0, input.multiple ? 8 : 1).forEach(file => transfer.items.add(file));
                input.files = transfer.files;
                input.dispatchEvent(new Event('change', { bubbles: true }));
            });
        });
        let previewUrl;
        select('[data-main-pdf]')?.addEventListener('change', event => {
            if (previewUrl) URL.revokeObjectURL(previewUrl);
            const file = event.target.files[0];
            const thumbnail = select('[data-pdf-thumbnail]');
            const pdf = file && file.type === 'application/pdf';
            thumbnail.hidden = !pdf;
            if (pdf) {
                previewUrl = URL.createObjectURL(file);
                thumbnail.src = previewUrl + '#page=1&toolbar=0&navpanes=0';
            } else thumbnail.removeAttribute('src');
        });
        update();
    });
})();
