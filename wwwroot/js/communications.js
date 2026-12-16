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
        const card = event.target.closest('a[data-announcement-popup]');
        const popup = card && document.getElementById(card.dataset.announcementPopup);
        if (popup && event.button === 0 && !event.metaKey && !event.ctrlKey && !event.shiftKey && !event.altKey) {
            event.preventDefault();
            open(popup);
            const unread = card.querySelector('.comms-new');
            if (unread) {
                const url = new URL(card.href);
                url.searchParams.set('handler', 'Read');
                fetch(url).then(response => {
                    if (response.status === 204) {
                        unread.remove();
                        const badge = document.querySelector('[data-announcement-unread-badge]');
                        if (badge) {
                            const next = Math.max(0, (Number(badge.textContent.trim()) || 0) - 1);
                            if (next === 0) badge.remove();
                            else badge.textContent = String(next);
                        }
                    }
                }).catch(() => {});
            }
            return;
        }
        const locked = event.target.closest('[aria-disabled="true"]');
        if (locked) {
            event.preventDefault();
            return;
        }
        const trigger = event.target.closest('[data-open-comms]');
        if (trigger) open(document.getElementById(trigger.dataset.openComms));
        if (event.target.closest('[data-close-comms]')) {
            const dialog = event.target.closest('dialog');
            const form = dialog?.querySelector('[data-circular-editor]');
            if (form && !form.dispatchEvent(new Event('circular:close', { cancelable: true }))) return;
            dialog?.close();
        }
    });

    page.querySelectorAll('dialog[data-comms-open="true"]').forEach(open);
    page.querySelectorAll('[data-comms-auto]').forEach(element => {
        element.addEventListener('change', () => element.form.requestSubmit());
    });

    const confirmation = document.createElement('dialog');
    confirmation.className = 'comms-confirm score-surface';
    confirmation.setAttribute('aria-labelledby', 'comms-confirm-title');
    confirmation.innerHTML = '<form method="dialog"><h2 id="comms-confirm-title">Confirm action</h2><p></p><div data-confirm-recipients></div><div class="comms-sheet-actions"><button value="cancel" class="dashboard-button company-cancel-button" autofocus>Cancel</button><button value="confirm" class="dashboard-button company-primary-button">Confirm</button></div></form>';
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
        const sendEmailCheck = form.querySelector('[data-send-email]');
        const willEmail = form.dataset.wizard === 'true' && (!sendEmailCheck || sendEmailCheck.checked);
        const empWord = Number(count) === 1 ? 'employee' : 'employees';
        confirmation.querySelector('p').textContent = button.dataset.confirm ?? (form.hasAttribute('data-circular-editor')
            ? `Publish to ${count} ${empWord}?` : (
            `${form.querySelector('[data-publish-later]:checked') ? 'Schedule' : 'Publish'} this announcement for ${count} active ${empWord}?` +
            (willEmail ? ' Eligible employees will also receive an email when it goes live.' : ' Employees will see it in their Notification Bell and Announcements inbox (no email will be sent).')));
        const recipients = button.dataset.confirmList && document.getElementById(button.dataset.confirmList);
        confirmation.querySelector('[data-confirm-recipients]').replaceChildren(
            ...(recipients instanceof HTMLTemplateElement ? [recipients.content.cloneNode(true)] : []));
        pending = button;
        confirmation.returnValue = '';
        open(confirmation);
    });

    page.querySelectorAll('[data-announcement-admin]').forEach(detail => {
        const tabs = [...detail.querySelectorAll('[data-announcement-tab]')];
        const panels = [...detail.querySelectorAll('[data-announcement-panel]')];
        const filter = detail.querySelector('[data-ack-filter]');
        const search = detail.querySelector('[data-ack-search]');
        const rows = [...detail.querySelectorAll('[data-ack-row]')];
        const summaryTiles = [...detail.querySelectorAll('[data-summary-filter]')];
        const activityRows = [...detail.querySelectorAll('[data-activity-kind]')];
        const emailActivityEmpty = detail.querySelector('[data-email-activity-empty]');
        const previewLink = detail.querySelector("[data-next-email-preview]");
        const indicator = detail.querySelector('.announcement-tab-indicator');
        let emailOnly = false;
        let summaryFilter = null;
        const updateTiles = () => summaryTiles.forEach(tile =>
            tile.setAttribute('aria-pressed', String(tile.dataset.summaryFilter === summaryFilter)));
        const filterActivity = () => {
            activityRows.forEach(row => row.hidden = emailOnly && row.dataset.activityKind !== 'email');
            emailActivityEmpty.hidden = !emailOnly || activityRows.some(row => !row.hidden);
        };
        const moveIndicator = () => {
            const selected = tabs.find(tab => tab.getAttribute('aria-selected') === 'true');
            if (!selected) return;
            indicator.style.width = `${selected.offsetWidth}px`;
            indicator.style.transform = `translateX(${selected.offsetLeft}px)`;
        };
        if (typeof ResizeObserver !== 'undefined') {
            const observer = new ResizeObserver(moveIndicator);
            tabs.forEach(tab => observer.observe(tab));
            document.addEventListener('hrms:before-navigate', () => observer.disconnect(), { once: true });
        }
        const empty = detail.querySelector('[data-ack-empty]');
        const filterRows = () => {
            const term = search.value.trim().toLocaleLowerCase();
            rows.forEach(row => {
                row.hidden = (filter.value !== '' && row.dataset.ackRow !== filter.value) ||
                    !row.dataset.ackName.toLocaleLowerCase().includes(term);
            });
            if (empty) empty.hidden = rows.some(row => !row.hidden);
            updateTiles();
        };
        const activate = (key, focus = false) => {
            const index = tabs.findIndex(tab => tab.dataset.announcementTab === key);
            if (index < 0) return;
            tabs.forEach((tab, position) => {
                tab.setAttribute('aria-selected', String(position === index));
                tab.tabIndex = position === index ? 0 : -1;
            });
            moveIndicator();
            panels.forEach(panel => panel.hidden = panel.dataset.announcementPanel !== key);
            if (previewLink) previewLink.hidden = key === "email";
            if (focus) tabs[index].focus();
        };
        const openTab = (key, focus = false) => {
            summaryFilter = null;
            emailOnly = false;
            filter.value = '';
            search.value = '';
            filterRows();
            filterActivity();
            activate(key, focus);
        };
        tabs.forEach((tab, index) => {
            tab.addEventListener('click', () => openTab(tab.dataset.announcementTab));
            tab.addEventListener('keydown', event => {
                const target = { ArrowLeft: (index + tabs.length - 1) % tabs.length,
                    ArrowRight: (index + 1) % tabs.length, Home: 0, End: tabs.length - 1 }[event.key];
                if (target === undefined) return;
                event.preventDefault();
                openTab(tabs[target].dataset.announcementTab, true);
            });
        });
        detail.querySelectorAll('[data-announcement-jump]').forEach(button => button.addEventListener('click', () => {
            const requested = button.dataset.summaryFilter;
            const selected = summaryFilter === requested ? null : requested ?? null;
            openTab(button.dataset.announcementJump, true);
            summaryFilter = selected;
            emailOnly = selected === 'email';
            if (selected === 'pending' || selected === 'acknowledged') filter.value = selected;
            filterRows();
            filterActivity();
        }));
        search.addEventListener('input', filterRows);
        filter.addEventListener('change', () => {
            summaryFilter = filter.value;
            filterRows();
        });
        const bannerButtons = detail.querySelectorAll('[data-banner-size]');
        bannerButtons.forEach(button => button.addEventListener('click', () => {
            detail.querySelector('[data-banner-stage]').dataset.size = button.dataset.bannerSize;
            bannerButtons.forEach(option => option.setAttribute('aria-pressed', String(option === button)));
        }));
        const sizeButtons = detail.querySelectorAll('[data-preview-size]');
        sizeButtons.forEach(button => button.addEventListener('click', () => {
            detail.querySelector('[data-email-frame]').dataset.size = button.dataset.previewSize;
            sizeButtons.forEach(option => option.setAttribute('aria-pressed', String(option === button)));
        }));
        const initialTab = new URL(location.href).searchParams.get('detailTab');
        activate(initialTab === 'ack' ? 'ack' : 'email');
        if (!matchMedia('(prefers-reduced-motion: reduce)').matches) {
            const started = performance.now();
            const counts = detail.querySelectorAll('[data-announcement-count]');
            const frame = now => {
                const progress = Math.min(1, (now - started) / 260);
                counts.forEach(count => count.textContent = Math.round(Number(count.dataset.announcementCount) * (1 - (1 - progress) ** 3)));
                if (progress < 1 && detail.isConnected) requestAnimationFrame(frame);
            };
            requestAnimationFrame(frame);
        }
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
        const audience = all('[data-recipient-count]');
        const companyGroups = all('[data-company-audience]');
        const steps = all('[data-comms-step]');
        const wizard = form.dataset.wizard === 'true';
        const start = select('[data-start-time]');
        const end = select('[data-end-time]');
        const later = select('[data-publish-later]');
        const notice = select('[data-comms-error]');
        let index = 0;

        const update = () => {
            companyGroups.forEach(group => {
                const entireCompany = group.querySelector('[data-whole-company]').checked;
                group.querySelectorAll('[data-department]').forEach(department => {
                    department.disabled = entireCompany || department.dataset.disabledEmpty === "true";
                });
            });
            const count = audience.reduce((total, option) =>
                total + (option.checked && !option.disabled ? Number(option.dataset.recipientCount) : 0), 0);
            select('[data-confirmed-count]').value = String(count);
            select('[data-recipient-total]').textContent = String(count);
            const summary = select('[data-circular-publish-summary]');
            if (summary) summary.textContent = `${form.dataset.circularMode ?? 'Publish'} · ${count} ${count === 1 ? 'employee' : 'employees'}`;
            if (!wizard) return;
            const startField = select('[data-start-field]');
            if (later && startField && start) {
                startField.hidden = !later.checked;
                start.required = later.checked;
                const tlStart = select('[data-timeline-start]');
                if (tlStart) tlStart.textContent = later.checked ? start.value.replace('T', ' ') || 'Choose a publication time' : 'On publication';
                const pubLabel = select('[data-publish-label]');
                if (pubLabel) pubLabel.textContent = later.checked ? 'Schedule' : 'Publish';
            }
            const tlEnd = select('[data-timeline-end]');
            if (tlEnd && end) tlEnd.textContent = end.value.replace('T', ' ') || 'No expiry set';
            const sendEmail = select('[data-send-email]');
            const delivSummary = select('[data-delivery-summary]');
            if (sendEmail && delivSummary) {
                delivSummary.textContent = sendEmail.checked
                    ? 'Eligible employees will receive an in-app notification and an email when this announcement goes live.'
                    : 'Eligible employees will receive an in-app notification only (no email will be sent).';
            }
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
        form.addEventListener('focusin', event => {
            if (!form.hasAttribute('data-circular-editor') || event.target.name !== 'intent') return;
            form.dataset.circularMode = event.target.value === 'draft' ? 'Draft' : 'Publish';
            update();
        });
        form.addEventListener('input', update);
        form.addEventListener('change', update);
        if (wizard) {
            select('[data-comms-next]').addEventListener('click', () => {
                const invalid = steps[index].querySelector(':invalid');
                if (invalid?.reportValidity) {
                    invalid.reportValidity();
                    return;
                }
                if (index === 1 && !audience.some(option => option.checked && !option.disabled)) {
                    notice.textContent = 'Select at least one company or department.';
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
            const pdf = file && (file.type === 'application/pdf' || /\.pdf$/i.test(file.name));
            thumbnail.hidden = !pdf;
            if (pdf) {
                previewUrl = URL.createObjectURL(file);
                thumbnail.src = previewUrl + '#page=1&toolbar=0&navpanes=0';
            } else thumbnail.removeAttribute('src');
        });
        update();
    });
    page.querySelectorAll('[data-circular-categories]').forEach(bar => {
        const row = bar.querySelector('[role=radiogroup]');
        const chips = [...row.querySelectorAll('[role=radio]')];
        const setTabStop = chip => chips.forEach(option => option.tabIndex = option === chip ? 0 : -1);
        const updateFade = () => {
            const bounds = row.getBoundingClientRect();
            const first = chips[0].getBoundingClientRect();
            const last = chips.at(-1).getBoundingClientRect();
            bar.dataset.overflow = [
                Math.min(first.left, last.left) < bounds.left ? 'left' : '',
                Math.max(first.right, last.right) > bounds.right ? 'right' : ''
            ].filter(Boolean).join(' ');
        };
        setTabStop(chips.find(chip => chip.getAttribute('aria-checked') === 'true') ?? chips[0]);
        row.addEventListener('scroll', updateFade, { passive: true });
        row.addEventListener('focusin', event => {
            if (chips.includes(event.target)) setTabStop(event.target);
        });
        row.addEventListener('keydown', event => {
            const index = chips.indexOf(event.target);
            if (index < 0) return;
            if (event.key === ' ') {
                event.preventDefault();
                event.target.click();
                return;
            }
            const step = getComputedStyle(row).direction === 'rtl' ? -1 : 1;
            const next = {
                ArrowLeft: (index - step + chips.length) % chips.length,
                ArrowRight: (index + step + chips.length) % chips.length,
                ArrowUp: (index - 1 + chips.length) % chips.length,
                ArrowDown: (index + 1) % chips.length,
                Home: 0,
                End: chips.length - 1
            }[event.key];
            if (next === undefined) return;
            event.preventDefault();
            chips[next].focus();
        });
        if (typeof ResizeObserver !== 'undefined') {
            const observer = new ResizeObserver(updateFade);
            observer.observe(row);
            const cleanup = () => {
                if (bar.isConnected) return;
                observer.disconnect();
                document.removeEventListener('hrms:page-ready', cleanup);
            };
            document.addEventListener('hrms:page-ready', cleanup);
        }
        updateFade();
    });

    page.querySelectorAll('[data-circular-search]').forEach(form => {
        const search = form.elements.search;
        let timer;
        search.addEventListener('input', () => {
            clearTimeout(timer);
            timer = setTimeout(() => { if (form.isConnected) form.requestSubmit(); }, 280);
        });
        form.addEventListener('submit', () => clearTimeout(timer));
    });

    const circularGroups = page.querySelector('[data-circular-groups]');
    circularGroups?.addEventListener('click', event => {
        const button = event.target.closest('[data-circular-sort]');
        if (!button) return;
        const ascending = button.closest('th').getAttribute('aria-sort') !== 'ascending';
        const byDate = (left, right) => (ascending ? 1 : -1) * left.localeCompare(right);
        const months = [...circularGroups.querySelectorAll('[data-circular-month]')];
        months.sort((left, right) => byDate(left.dataset.circularMonth, right.dataset.circularMonth));
        months.forEach(month => {
            const sort = month.querySelector('[data-circular-sort]');
            sort.closest('th').setAttribute('aria-sort', ascending ? 'ascending' : 'descending');
            sort.textContent = ascending ? 'Date ↑' : 'Date ↓';
            const body = month.querySelector('tbody');
            const rows = [...body.rows];
            rows.sort((left, right) => byDate(left.dataset.circularDate, right.dataset.circularDate));
            body.append(...rows);
        });
        circularGroups.append(...months);
        button.focus();
    });

    page.querySelectorAll('[data-circular-detail]').forEach(detail => {
        detail.querySelector('[data-circular-fullscreen]')?.addEventListener('click', event => {
            const link = event.currentTarget;
            const viewer = detail.querySelector('[data-circular-document] iframe');
            if (!document.fullscreenEnabled || typeof viewer?.requestFullscreen !== 'function') return;
            event.preventDefault();
            viewer.requestFullscreen().catch(() => location.assign(link.href));
        });
        detail.querySelector('[data-circular-download-all]')?.addEventListener('click', () =>
            detail.querySelectorAll('[data-circular-download]').forEach(link => link.click()));
        const tabs = [...detail.querySelectorAll('[data-circular-tab]')];
        if (tabs.length === 0) return;
        const panels = [...detail.querySelectorAll('[data-circular-panel]')];
        const indicator = detail.querySelector('.announcement-tab-indicator');
        let active = 0;
        const slide = () => {
            indicator.style.width = `${tabs[active].offsetWidth}px`;
            indicator.style.transform = `translateX(${tabs[active].offsetLeft}px)`;
        };
        const select = (index, focus = false) => {
            active = index;
            tabs.forEach((tab, position) => {
                tab.setAttribute('aria-selected', String(position === index));
                tab.tabIndex = position === index ? 0 : -1;
            });
            panels.forEach((panel, position) => panel.hidden = index !== position);
            slide();
            if (focus) tabs[index].focus();
        };
        tabs.forEach((tab, index) => {
            tab.addEventListener('click', () => select(index));
            tab.addEventListener('keydown', event => {
                const target = { ArrowLeft: (index + tabs.length - 1) % tabs.length,
                    ArrowRight: (index + 1) % tabs.length, Home: 0, End: tabs.length - 1 }[event.key];
                if (target === undefined) return;
                event.preventDefault();
                select(target, true);
            });
        });
        if (typeof ResizeObserver !== 'undefined') {
            const observer = new ResizeObserver(slide);
            tabs.forEach(tab => observer.observe(tab));
            document.addEventListener('hrms:page-ready', () => {
                if (!detail.isConnected) observer.disconnect();
            });
        }
        select(0);
        const search = detail.querySelector('[data-circular-ack-search]');
        const filter = detail.querySelector('[data-circular-ack-filter]');
        if (search && filter) {
            const rows = [...detail.querySelectorAll('[data-circular-ack-row]')];
            const update = () => {
                const term = search.value.trim().toLocaleLowerCase();
                rows.forEach(row => row.hidden = !row.dataset.ackName.toLocaleLowerCase().includes(term) ||
                    Boolean(filter.value && filter.value !== row.dataset.circularAckRow));
                detail.querySelector('[data-circular-ack-empty]').hidden = rows.some(row => !row.hidden);
            };
            search.addEventListener('input', update);
            filter.addEventListener('change', update);
        }
    });

    page.querySelectorAll('[data-circular-editor]').forEach(form => {
        const dialog = form.closest('dialog');
        const search = form.querySelector('[data-audience-search]');
        const companies = [...form.querySelectorAll('[data-company-audience]')];
        search.addEventListener('input', () => {
            const term = search.value.trim().toLocaleLowerCase();
            companies.forEach(group => {
                const companyMatches = group.dataset.companyName.toLocaleLowerCase().includes(term);
                const departments = [...group.querySelectorAll('[data-department-name]')];
                departments.forEach(row => row.hidden = !companyMatches &&
                    !row.dataset.departmentName.toLocaleLowerCase().includes(term));
                group.hidden = !companyMatches && !departments.some(row => !row.hidden);
            });
        });
        const main = form.querySelector('[data-main-pdf]');
        const files = form.querySelector('[data-circular-files]');
        const mainPreview = form.querySelector('[data-main-file-preview]');
        const count = form.querySelector('[data-circular-file-count]');
        const chips = form.querySelector('[data-circular-file-chips]');
        const error = form.querySelector('[data-file-error]');
        const assigned = Number(count.dataset.savedCount);
        const size = file => file.size < 1024 * 1024 ? `${Math.ceil(file.size / 1024)} KB` :
            `${(file.size / (1024 * 1024)).toFixed(1)} MB`;
        const change = input => input.dispatchEvent(new Event('change', { bubbles: true }));
        const updateFiles = () => {
            const pdf = main.files[0];
            mainPreview.hidden = !pdf;
            form.querySelector('[data-main-file-name]').textContent = pdf?.name ?? '';
            form.querySelector('[data-main-file-size]').textContent = pdf ? size(pdf) : '';
            count.textContent = `${assigned + files.files.length} of 8 files`;
            const rendered = [...files.files].map((file, index) => {
                const chip = document.createElement('li');
                chip.className = 'score-pill';
                chip.dataset.tone = 'neutral';
                chip.append(`${file.name} · ${size(file)} `);
                const remove = document.createElement('button');
                remove.type = 'button';
                remove.className = 'circular-file-remove';
                remove.textContent = '×';
                remove.setAttribute('aria-label', `Remove ${file.name}`);
                remove.addEventListener('click', () => {
                    const transfer = new DataTransfer();
                    [...files.files].filter((_, position) => position !== index).forEach(entry => transfer.items.add(entry));
                    files.files = transfer.files;
                    change(files);
                    (chips.querySelector('button') ?? files).focus();
                });
                chip.append(remove);
                return chip;
            });
            chips.replaceChildren(...rendered);
            const supporting = [...files.files];
            const mb = 1024 * 1024;
            const message = pdf && (!/\.pdf$/i.test(pdf.name) || pdf.size > 20 * mb) ? 'Choose a PDF no larger than 20 MB.' :
                supporting.some(file => file.size > 10 * mb) ? 'Keep each supporting file under 10 MB.' :
                assigned + supporting.length > 8 ? 'Keep the total at eight supporting files or fewer.' :
                supporting.reduce((total, file) => total + file.size, pdf?.size ?? 0) > 36 * mb ?
                    'Keep the combined upload under 36 MB.' : '';
            error.textContent = message;
            error.hidden = !message;
            main.setCustomValidity(message);
        };
        main.addEventListener('change', updateFiles);
        files.addEventListener('change', updateFiles);
        form.querySelector('[data-replace-pdf]').addEventListener('click', () => main.click());
        form.querySelector('[data-remove-pdf]').addEventListener('click', () => {
            main.value = '';
            change(main);
            main.focus();
        });

        const showValidation = field => {
            const message = [...form.querySelectorAll('[data-valmsg-for]')].find(element => element.dataset.valmsgFor === field.name);
            if (!message) return;
            message.textContent = field.validationMessage;
            message.classList.toggle('field-validation-error', !field.validity.valid);
        };
        form.addEventListener('invalid', event => showValidation(event.target), true);
        form.addEventListener('input', event => {
            if (event.target.validity?.valid) showValidation(event.target);
        });

        const signature = () => [...new FormData(form).entries()]
            .filter(([name, value]) => !['Input.ConfirmedCount', '__RequestVerificationToken'].includes(name) &&
                (!(value instanceof File) || value.name !== ''))
            .map(([name, value]) => [name, value instanceof File ? [value.name, value.size, value.lastModified] : value]);
        const initially = JSON.stringify(signature());
        const canClose = () => JSON.stringify(signature()) === initially || window.confirm('Discard unsaved circular changes?');
        dialog.addEventListener('cancel', event => { if (!canClose()) event.preventDefault(); });
        form.addEventListener('circular:close', event => { if (!canClose()) event.preventDefault(); });
    });
})();
