(() => {
    'use strict';
    const page=document.querySelector('.kpi-appraisal-page');
    if(!page||page.dataset.appraisalReady==='true')return;
    page.dataset.appraisalReady='true';
    if(page.classList.contains('my-appraisal-page')){
        page.querySelectorAll('[data-my-disclosure]').forEach(details=>details.addEventListener('toggle',()=>details.querySelector(':scope > summary')?.setAttribute('aria-expanded',String(details.open))));
        const filters=page.querySelector('[data-my-review-filters]');
        if(filters){let submitted=false;const apply=()=>{if(!submitted){submitted=true;filters.requestSubmit();}};
            filters.addEventListener('change',apply);
            filters.addEventListener('submit',()=>{page.setAttribute('aria-busy','true');page.classList.add('my-review-loading');setTimeout(()=>{page.removeAttribute('aria-busy');page.classList.remove('my-review-loading');submitted=false;},8000);});
            window.addEventListener('pageshow',()=>{submitted=false;page.removeAttribute('aria-busy');page.classList.remove('my-review-loading');});
        }
    }
    const breakdownButton = page.querySelector('[data-score-breakdown]');
    const closeBreakdown = () => {
        if (!breakdownButton) return;
        breakdownButton.setAttribute('aria-expanded', 'false');
        document.getElementById(breakdownButton.getAttribute('aria-controls')).hidden = true;
    };
    closeBreakdown();
    window.addEventListener('pageshow', closeBreakdown);
    breakdownButton?.addEventListener('click', () => {
        const expanded = breakdownButton.getAttribute('aria-expanded') !== 'true';
        breakdownButton.setAttribute('aria-expanded', String(expanded));
        document.getElementById(breakdownButton.getAttribute('aria-controls')).hidden = !expanded;
    });
    function bindMetricFilters(buttons, region, matches, empty) {
        if (!region || buttons.length === 0) return;
        buttons.forEach(button => button.addEventListener('click', () => {
            buttons.forEach(tile => tile.setAttribute('aria-pressed', String(tile === button)));
            const visibleCount = matches(button);
            empty.hidden = visibleCount > 0;
        }));
    }
    const breakdown = page.querySelector('#corporate-kpi-breakdown');
    const corporateRows = [...page.querySelectorAll('[data-corporate-breakdown-row]')];
    bindMetricFilters([...page.querySelectorAll('[data-corporate-metric]')], breakdown, button => {
        const filter = button.dataset.corporateMetric;
        breakdown.hidden = false;
        breakdownButton?.setAttribute('aria-expanded', 'true');
        breakdown.querySelector('tfoot').hidden = filter !== 'all';
        return corporateRows.filter(row => {
            row.hidden = filter !== 'all' && row.dataset.corporateBreakdownRow !== filter;
            return !row.hidden;
        }).length;
    }, page.querySelector('[data-corporate-breakdown-empty]'));

    const teamRecords = page.querySelector('#team-review-records');
    const teamRows = [...page.querySelectorAll('[data-review-metric-row]')];
    bindMetricFilters([...page.querySelectorAll('[data-review-metric]')], teamRecords, button => {
        const filter = button.dataset.reviewMetric;
        return teamRows.filter(row => {
            row.hidden = filter !== 'all' && row.dataset[filter] !== 'true';
            return !row.hidden;
        }).length;
    }, page.querySelector('[data-review-metric-empty]'));

    if (typeof matchMedia === 'function' && !matchMedia('(prefers-reduced-motion: reduce)').matches) {
        page.querySelectorAll('[data-appraisal-count]').forEach(counter => {
            const total = Number(counter.textContent.trim());
            if (!Number.isInteger(total) || total <= 0) return;
            const readable = document.createElement('span');
            readable.className = 'visually-hidden';
            readable.textContent = counter.textContent;
            counter.after(readable);
            counter.setAttribute('aria-hidden', 'true');
            const start = performance.now();
            const tick = now => {
                if (!counter.isConnected) return;
                const fraction = Math.min(1, (now - start) / 280);
                counter.textContent = String(Math.round(total * (1 - (1 - fraction) ** 3)));
                if (fraction < 1) requestAnimationFrame(tick);
            };
            requestAnimationFrame(tick);
        });
    }
    const attentionPanel = page.querySelector('[data-score-attention]');
    if (attentionPanel) {
        const filter = attentionPanel.querySelector('[data-score-issue-filter]');
        const issues = [...attentionPanel.querySelectorAll('[data-score-issue]')];
        const more = attentionPanel.querySelector('[data-score-show-all]');
        const count = attentionPanel.querySelector('.corporate-kpi-issue-count');
        let showAll = false;
        const update = () => {
            const matches = issues.filter(issue => !filter.value || issue.dataset[filter.value] === 'true');
            issues.forEach(issue => { issue.hidden = true; });
            matches.slice(0, showAll ? matches.length : 3).forEach(issue => { issue.hidden = false; });
            count.textContent = String(matches.length);
            more.hidden = showAll || matches.length <= 3;
            attentionPanel.querySelector('[data-score-no-issues]').hidden = matches.length > 0;
            attentionPanel.querySelector('[data-score-issue-result]').textContent =
                t('{0} of {1} issues shown', Math.min(matches.length, showAll ? matches.length : 3), matches.length);
        };
        filter.addEventListener('change', () => { showAll = false; update(); });
        more.addEventListener('click', () => { showAll = true; update(); });
        update();
    }
    const objectiveDialog = page.querySelector('[data-objective-dialog]');
    if (objectiveDialog) {
        const cycleField = objectiveDialog.querySelector('[name="Input.CycleId"]');
        const parentField = objectiveDialog.querySelector('[name="Input.ParentVersionId"]');
        let opener;
        const updateParents = () => {
            if (!parentField) return;
            for (const option of parentField.querySelectorAll('[data-parent-cycle]')) {
                option.disabled = option.hidden = option.dataset.parentCycle !== cycleField.value;
            }
            if (parentField.selectedOptions[0]?.disabled) parentField.value = '';
        };
        const open = () => {
            if (!objectiveDialog.open) objectiveDialog.showModal();
            cycleField.focus();
        };
        cycleField.addEventListener('change', updateParents);
        updateParents();
        page.addEventListener('click', event => {
            const link = event.target.closest('[data-objective-open]');
            if (!link || event.defaultPrevented || event.button !== 0 ||
                event.metaKey || event.ctrlKey || event.shiftKey || event.altKey || !objectiveDialog.showModal) return;
            event.preventDefault();
            opener = link;
            open();
        });
        for (const close of objectiveDialog.querySelectorAll('[data-objective-close]'))
            close.addEventListener('click', () => objectiveDialog.close());
        objectiveDialog.addEventListener('close', () => {
            if (opener?.isConnected) opener.focus();
        });
        if (objectiveDialog.dataset.objectiveAuto === 'true' && objectiveDialog.showModal) open();
    }
    const actualSource = page.querySelector('[data-kpi-actual-source]');
    if (actualSource) {
        const examples = page.querySelectorAll('[data-kpi-source-example]');
        const showExample = () => {
            examples.forEach(example => { example.hidden = example.dataset.kpiSourceExample !== actualSource.value; });
        };
        actualSource.addEventListener('change', showExample);
        showExample();
    }
    const statusChips = page.querySelector('[data-kpi-chips]');
    if (statusChips) {
        const records = [...page.querySelectorAll('[data-kpi-record]')];
        const buttons = [...statusChips.querySelectorAll('[data-kpi-filter]')];
        const empty = page.querySelector('[data-kpi-no-status]');
        const announcement = page.querySelector('[data-kpi-filter-result]');
        statusChips.hidden = false;
        statusChips.addEventListener('click', event => {
            const button = event.target.closest('[data-kpi-filter]');
            if (!button) return;
            const status = button.dataset.kpiFilter;
            buttons.forEach(chip => chip.setAttribute('aria-pressed', String(chip === button)));
            records.forEach(record => { record.hidden = status !== 'all' && record.dataset.kpiRecord !== status; });
            const visibleView = page.querySelector('[data-corporate-view]:not([hidden])');
            const count = records.filter(record => !record.hidden && (!visibleView || visibleView.contains(record))).length;
            empty.hidden = status === 'all' || count > 0;
            announcement.textContent = t('{0} KPIs shown on this page', count);

        });
    }

    const viewLinks = [...page.querySelectorAll('[data-corporate-view-select]')];
    viewLinks.forEach(link => link.addEventListener('click', event => {
        if(event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
        event.preventDefault(); event.stopPropagation();
        const target = link.dataset.corporateViewSelect;
        const current = page.querySelector('[data-corporate-view]:not([hidden])');
        if(current?.dataset.corporateView === target) return;
        viewLinks.forEach(item => { if(item === link) item.setAttribute('aria-current','page'); else item.removeAttribute('aria-current'); });
        page.querySelectorAll('[data-corporate-view]').forEach(panel => {
            panel.hidden = panel.dataset.corporateView !== target;
            if(!panel.hidden && !matchMedia('(prefers-reduced-motion: reduce)').matches)
                panel.animate([{opacity:.65},{opacity:1}], {duration:150, easing:'ease-out'});
        });
        const url = new URL(location.href);
        if(target === 'table') url.searchParams.set('Mode','table'); else url.searchParams.delete('Mode');
        history.replaceState(history.state,'',url);
        const filters = page.querySelector('.corporate-kpi-filters');
        let mode = filters?.querySelector('input[name="Mode"]');
        if(target === 'table' && filters && !mode){mode=document.createElement('input');mode.type='hidden';mode.name='Mode';filters.append(mode);}
        if(mode){mode.value=target==='table'?'table':'';mode.disabled=target!=='table';}
        page.querySelectorAll('.appraisal-page-controls a').forEach(item => {
            const next=new URL(item.href);if(target==='table')next.searchParams.set('Mode','table');else next.searchParams.delete('Mode');item.href=next.href;
        });
    }));

    const chipWindow = page.querySelector('.corporate-kpi-chip-window');
    if (chipWindow && statusChips) {
        const updateChipEdges = () => {
            chipWindow.classList.toggle('has-left', statusChips.scrollLeft > 2);
            chipWindow.classList.toggle('has-right', statusChips.scrollLeft + statusChips.clientWidth < statusChips.scrollWidth - 2);
        };
        statusChips.addEventListener('scroll', updateChipEdges, { passive: true });
        new ResizeObserver(updateChipEdges).observe(statusChips);
        updateChipEdges();
        const viewToggle = page.querySelector('.corporate-kpi-status-actions .corporate-kpi-views');
        const actions = page.querySelector('.corporate-kpi-status-actions');
        const header = page.querySelector('.corporate-kpi-strip');
        const mobile = matchMedia('(max-width: 639px)');
        const moveViewToggle = () => {
            if (!viewToggle || !header || !actions) return;
            if (mobile.matches) header.append(viewToggle);
            else actions.prepend(viewToggle);
        };
        mobile.addEventListener('change', moveViewToggle);
        moveViewToggle();
    }

    const stickyBar = page.querySelector('.corporate-kpi-status-bar');
    if (stickyBar) {
        const scroller = page.closest('.dashboard-main');
        const navbar = document.querySelector('.dashboard-topbar');
        const sentinel = stickyBar.previousElementSibling;
        let scheduled = false;
        const updateSticky = () => {
            scheduled = false;
            if (!stickyBar.isConnected) { scroller?.removeEventListener('scroll', schedule); return; }
            const height = navbar?.getBoundingClientRect().height || 80;
            page.style.setProperty('--topbar-h', `${height}px`);
            const top = navbar?.getBoundingClientRect().bottom || height;
            stickyBar.classList.toggle('is-stuck', sentinel.getBoundingClientRect().top < top);
        };
        const schedule = () => { if (!scheduled) { scheduled = true; requestAnimationFrame(updateSticky); } };
        scroller?.addEventListener('scroll', schedule, {passive:true});
        if (navbar && typeof ResizeObserver !== 'undefined') {
            const observer = new ResizeObserver(() => {
                if (!stickyBar.isConnected) observer.disconnect(); else schedule();
            });
            observer.observe(navbar);
        }
        updateSticky();
    }

    const statusGuide = page.querySelector('#corporate-kpi-status-guide');
    const statusGuideButton = page.querySelector('[popovertarget="corporate-kpi-status-guide"]');
    if (statusGuide && statusGuideButton) {
        statusGuide.addEventListener('toggle', event => {
            if (event.newState === 'closed') statusGuideButton.focus({ preventScroll: true });
        });
    }

    const kpiFilters = page.querySelector('[data-auto-kpi-filters]');
    let kpiSearchTimer;
    const applyKpiFilters = () => {
        clearTimeout(kpiSearchTimer);
        kpiFilters?.requestSubmit();
    };
    kpiFilters?.querySelectorAll('select').forEach(select =>
        select.addEventListener('change', applyKpiFilters));
    kpiFilters?.addEventListener('submit', () => clearTimeout(kpiSearchTimer));

    const kpiSearch = page.querySelector('#corporate-kpi-search');
    const clearKpiSearch = page.querySelector('[data-kpi-clear-search]');
    const resetKpi = page.querySelector('[data-kpi-reset]');
    const syncKpiReset = () => {
        if (!resetKpi || !kpiFilters) return;
        resetKpi.hidden = kpiFilters.elements.CycleFilter.value === kpiFilters.dataset.defaultCycle
            && kpiFilters.elements.Archived.value === 'false' && !kpiSearch.value.trim();
    };
    kpiFilters?.addEventListener('input', syncKpiReset);
    kpiFilters?.addEventListener('change', syncKpiReset);
    resetKpi?.addEventListener('click', () => {
        clearTimeout(kpiSearchTimer);
        sessionStorage.setItem('kpi-reset-focus', location.pathname);
        location.assign(resetKpi.dataset.resetUrl);
    });
    if (kpiSearch && sessionStorage.getItem('kpi-reset-focus') === location.pathname) {
        sessionStorage.removeItem('kpi-reset-focus');
        kpiSearch.focus({ preventScroll: true });
    }
    syncKpiReset();

    if (kpiSearch && clearKpiSearch) {
        const sync = () => { clearKpiSearch.hidden = !kpiSearch.value; };
        kpiSearch.addEventListener('input', event => {
            sync();
            clearTimeout(kpiSearchTimer);
            if (!event.isComposing) kpiSearchTimer = setTimeout(applyKpiFilters, 400);
        });
        clearKpiSearch.addEventListener('click', () => {
            kpiSearch.value = '';
            sync();
            kpiSearch.focus();
            applyKpiFilters();
        });
        sync();
    }

    const dismissCycleMenus = event => {
        page.querySelectorAll('.cycle-detail-menu[open]').forEach(menu => {
            if (!menu.contains(event.target) || (event.type === 'click' && event.target.closest('a[href]'))) {
                menu.open = false;
            }
        });
    };
    page.addEventListener('click', dismissCycleMenus);
    page.addEventListener('focusin', dismissCycleMenus);
    page.addEventListener('keydown', event => {
        if (event.key !== 'Escape') return;
        const menu = event.target.closest('.cycle-detail-dialog')?.querySelector('.cycle-detail-menu[open]');
        if (!menu) return;
        event.preventDefault();
        menu.open = false;
        menu.querySelector('summary').focus();
    });

    page.addEventListener('click', event => {
        const backdrop = event.target.closest('dialog.corporate-kpi-drawer[open]');
        if (backdrop && event.target === backdrop) {
            const bounds = backdrop.getBoundingClientRect();
            if (event.clientX < bounds.left || event.clientX > bounds.right ||
                event.clientY < bounds.top || event.clientY > bounds.bottom) {
                backdrop.close();
                return;
            }
        }
        const close = event.target.closest('[data-close-cycle-drawer]');
        if (close) {
            close.closest('dialog').close();
            return;
        }
        const link = event.target.closest('[data-cycle-drawer],[data-kpi-drawer]');
        if (!link || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
        const drawer = document.getElementById(link.dataset.cycleDrawer ?? link.dataset.kpiDrawer);
        if (typeof drawer?.showModal !== 'function') return;
        event.preventDefault();
        const restoreLinkFocus = !link.hasAttribute('data-kpi-drawer') || event.detail === 0;
        if (!restoreLinkFocus && document.activeElement === link) link.blur();
        drawer.querySelectorAll('.cycle-detail-menu[open], .cycle-detail-shift[open]').forEach(details => { details.open = false; });
        drawer.showModal();
        drawer.querySelector('h2')?.focus();
        if (restoreLinkFocus) drawer.addEventListener('close', () => link.focus({ preventScroll: true }), { once: true });
    });

    const savedKpi = page.querySelector('[data-kpi-drawer-auto="true"]');
    if (typeof savedKpi?.showModal === 'function' && !savedKpi.open) {
        savedKpi.showModal();
        savedKpi.querySelector('h2')?.focus({ preventScroll: true });
        savedKpi.addEventListener('close', () => {
            const url = new URL(window.location.href);
            if (url.searchParams.has('FocusKpiId')) {
                url.searchParams.delete('FocusKpiId');
                window.history.replaceState(window.history.state, '', url);
            }
            const opener = [...page.querySelectorAll('[data-kpi-drawer]')]
                .find(link => link.dataset.kpiDrawer === savedKpi.id);
            (opener ?? page.querySelector('[data-objective-open]'))?.focus({ preventScroll: true });
        }, { once: true });
    }

    page.querySelectorAll('[data-cycle-transition-link]').forEach(link => {
        link.addEventListener('click', event => {
            const form = document.getElementById(link.hash.slice(1));
            if (!form) return;
            event.preventDefault();
            link.closest('details').open = false;
            form.hidden = false;
            form.querySelector('[name="Input.Reason"]').focus();
        });
    });

    page.querySelectorAll('[data-cycle-shift]').forEach(panel => {
        const slider = panel.querySelector('input[type="range"]');
        const number = panel.querySelector('[data-shift-number]');
        const output = panel.querySelector('output');
        const hint = panel.querySelector('[data-shift-hint]');
        const preview = panel.querySelector('[data-shift-preview]');
        const apply = panel.querySelector('[data-shift-apply]');
        const reason = panel.querySelector('[data-shift-reason]');
        const rows = [...panel.querySelectorAll('[data-shift-date]')];
        const formatter = new Intl.DateTimeFormat('en-GB',
            { day: '2-digit', month: 'short', year: 'numeric', timeZone: 'UTC' });
        const refresh = () => {
            const days = Number(slider.value);
            const absolute = Math.abs(days);
            const label = days === 0 ? t('No change')
                : days < 0 ? t(absolute === 1 ? '{0} day earlier' : '{0} days earlier', absolute)
                : t(absolute === 1 ? '{0} day later' : '{0} days later', absolute);
            number.value = slider.value;
            slider.setAttribute('aria-valuetext', label);
            slider.style.setProperty('--shift-start', Math.min(50, (days + 30) / .6) + '%');
            slider.style.setProperty('--shift-end', Math.max(50, (days + 30) / .6) + '%');
            output.textContent = label;
            hint.hidden = days !== 0;
            preview.hidden = days === 0;
            let valid = true;
            rows.forEach(row => {
                const original = row.dataset.shiftDate;
                const date = new Date(original + 'T00:00:00Z');
                date.setUTCDate(date.getUTCDate() + days);
                const supported = Boolean(original) && date.getUTCFullYear() >= 1 && date.getUTCFullYear() <= 9999;
                valid &&= supported;
                row.querySelector('input').value = supported ? date.toISOString().slice(0, 10) : '';
                row.querySelector('[data-shift-after]').textContent = supported ? formatter.format(date) : '—';
                row.classList.toggle('is-changed', supported && days !== 0);
            });
            apply.hidden = days === 0 || !valid;
            if (days !== 0 && !valid) output.textContent = t('Some dates cannot be shifted. Review the dates in the cycle editor.');
            if (reason) {
                reason.hidden = apply.hidden;
                reason.querySelector('input').disabled = apply.hidden;
            }
        };
        const setDays = value => {
            slider.value = String(Math.max(-30, Math.min(30, Math.round(value))));
            refresh();
        };
        slider.addEventListener('input', refresh);
        number.addEventListener('input', () => {
            if (number.value !== '' && number.validity.valid) setDays(Number(number.value));
        });
        number.addEventListener('change', () => setDays(Number(number.value) || 0));
        panel.querySelectorAll('[data-shift-step]').forEach(button => button.addEventListener('click', () => {
            setDays(Number(slider.value) + Number(button.dataset.shiftStep));
        }));
        panel.querySelector('[data-shift-reset]').addEventListener('click', () => setDays(0));
        panel.querySelector('[data-shift-save]').addEventListener('submit', event => {
            if (apply.hidden) event.preventDefault();
        });
        refresh();
        panel.hidden = false;
    });

    const cycleEditor = page.querySelector('[data-cycle-editor]');
    if (cycleEditor?.dataset.cycleEditor) {
        const shift = /^#shift-cycle-(\d+)-(-?\d{1,2})$/.exec(window.location.hash);
        if (shift && shift[1] === cycleEditor.dataset.cycleEditor && Math.abs(Number(shift[2])) <= 30) {
            const offset = Number(shift[2]);
            const dates = ['PeriodStart', 'PeriodEnd', 'GoalsDue', 'SelfDue', 'ManagerDue', 'FinalizationDue']
                .map(name => cycleEditor.elements.namedItem('Input.' + name));
            const shifted = dates.map(input => {
                if (!input?.value) return '';
                const date = new Date(input.value + 'T00:00:00Z');
                date.setUTCDate(date.getUTCDate() + offset);
                return date.getUTCFullYear() >= 1 && date.getUTCFullYear() <= 9999 ? date.toISOString().slice(0, 10) : '';
            });
            if (shifted.every(Boolean)) {
                dates.forEach((input, index) => { input.value = shifted[index]; });
                const notice = cycleEditor.querySelector('[data-cycle-date-preview]');
                notice.textContent = t('Proposed dates are shown below. Review them and save the cycle to apply the change.');
                notice.hidden = false;
            }
        }
    }
    page.querySelectorAll('[data-kpi-reading]').forEach(point => {
        const output = point.closest('.corporate-kpi-history').querySelector('[data-kpi-reading-output]');
        const showReading = () => { output.textContent = point.dataset.kpiReading; };
        point.addEventListener('focus', showReading);
        point.addEventListener('pointerenter', showReading);
    });

    const templateStatus = page.querySelector('[data-template-filters] select[name="TemplateStatus"]');
    templateStatus?.addEventListener('change', () => templateStatus.form.requestSubmit());

    function initializeTemplateSections(editor) {
        const sectionRoot=editor.querySelector('[data-sections]');
        function field(label,name,type='text',extra='') {
            const wrapper=document.createElement('label');
            const caption=document.createElement('span');caption.textContent=label;
            const input=document.createElement(type==='textarea'?'textarea':'input');
            input.name=name;if(type!=='textarea') input.type=type;
            if(type==='number'){input.step='0.01';input.min='0';input.max='100';}
            else input.maxLength=type==='textarea'?2000:200;
            if(extra)input.value=extra;
            wrapper.append(caption,input);return wrapper;
        }
        function removeControl(kind) {
            const button=document.createElement('button');button.type='button';button.className='dashboard-button company-cancel-button appraisal-remove';button.dataset[kind==='section'?'removeSection':'removeCriterion']='';button.textContent=kind==='section'?t('Remove section'):t('Remove criterion');return button;
        }
        function reindexSections() {
            sectionRoot.querySelectorAll('[data-section-index]').forEach((section,n)=>{
                section.dataset.sectionIndex=String(n);
                const rewrite=(root,k)=>root.querySelectorAll('input,select,textarea,label,[data-valmsg-for]').forEach(element=>{
                    for(const attr of ['name','id','for','data-valmsg-for']){
                        const old=element.getAttribute(attr);if(!old)continue;
                        let value=old.replace(/Input\.Sections\[\d+\]/g,`Input.Sections[${n}]`).replace(/Input_Sections_\d+__/g,`Input_Sections_${n}__`);
                        if(k!==undefined)value=value.replace(/\.Criteria\[\d+\]/g,`.Criteria[${k}]`).replace(/_Criteria_\d+__/g,`_Criteria_${k}__`);
                        element.setAttribute(attr,value);
                    }
                });
                rewrite(section);section.querySelectorAll('[data-criterion]').forEach((criterion,k)=>rewrite(criterion,k));
            });
        }
        function sectionKind(section) {
            const select=section.querySelector('select[name$=".Kind"]');
            const root=section.querySelector('[data-criteria]');
            const add=section.querySelector('[data-add-criterion]');
            const apply=()=>{const kpi=select?.value==='KPI';if(root){root.hidden=kpi;root.querySelectorAll('input,textarea').forEach(x=>x.disabled=kpi);}if(add)add.hidden=kpi;};
            select?.addEventListener('change',apply);apply();
        }
        sectionRoot?.querySelectorAll('[data-section-index]').forEach(sectionKind);
        editor.querySelector('[data-add-section]')?.addEventListener('click',()=>{
            if(!sectionRoot||sectionRoot.children.length>=10)return;
            const n=sectionRoot.children.length;
            const section=document.createElement('section');section.className='appraisal-section-editor';section.dataset.sectionIndex=String(n);
            const grid=document.createElement('div');grid.className='appraisal-grid';
            grid.append(field(t('Section name'),`Input.Sections[${n}].Name`));
            const label=document.createElement('label');const caption=document.createElement('span');caption.textContent=t('Kind');const select=document.createElement('select');select.name=`Input.Sections[${n}].Kind`;
            for(const [value,text] of [['KPI',t('KPI goals')],['RATING',t('Rating criteria')]]){const option=document.createElement('option');option.value=value;option.textContent=text;select.append(option);}
            label.append(caption,select);grid.append(label,field(t('Section weight (%)'),`Input.Sections[${n}].Weight`,'number'));
            const info=document.createElement('p');info.textContent=t('KPI sections use agreed goals. In a rating section, criterion weights must total 100%.');
            const criteria=document.createElement('div');criteria.dataset.criteria='';
            const add=document.createElement('button');add.type='button';add.className='dashboard-button company-cancel-button';add.dataset.addCriterion='';add.textContent=t('Add rating criterion');
            section.append(removeControl('section'),grid,info,criteria,add);sectionRoot.append(section);sectionKind(section);grid.querySelector('input')?.focus();
        });
        sectionRoot?.addEventListener('click',event=>{
            const remove=event.target.closest('[data-remove-section],[data-remove-criterion]');
            if(remove){const target=remove.closest(remove.hasAttribute('data-remove-section')?'[data-section-index]':'[data-criterion]');target?.remove();reindexSections();return;}
            const add=event.target.closest('[data-add-criterion]');if(!add)return;
            const section=add.closest('[data-section-index]');const root=section.querySelector('[data-criteria]');const n=section.dataset.sectionIndex;const k=root.children.length;if(k>=30)return;
            const card=document.createElement('div');card.className='appraisal-criterion-editor';card.dataset.criterion='';const grid=document.createElement('div');grid.className='appraisal-grid';const prefix=`Input.Sections[${n}].Criteria[${k}]`;
            grid.append(field(t('Criterion name'),`${prefix}.Name`),field(t('Weight (%)'),`${prefix}.Weight`,'number'),field(t('Minimum rating'),`${prefix}.Minimum`,'number','0'),field(t('Maximum rating'),`${prefix}.Maximum`,'number','5'));
            const required=document.createElement('label');required.className='appraisal-check';const box=document.createElement('input');box.type='checkbox';box.name=`${prefix}.IsRequired`;box.value='true';box.checked=true;
            const unchecked=document.createElement('input');unchecked.type='hidden';unchecked.name=box.name;unchecked.value='false';required.append(box,document.createTextNode(t('Required')));
            card.append(removeControl('criterion'),grid,field(t('Rating guidance'),`${prefix}.Guidance`,'textarea'),field(t('Description'),`${prefix}.Description`,'textarea'),required,unchecked);root.append(card);grid.querySelector('input')?.focus();
        });
        if (sectionRoot && page.classList.contains('appraisal-cycles-page')) {
            let draggedSection;
            const decorate = section => {
                if (section.querySelector('.template-section-tools')) return;
                const tools = document.createElement('div');
                tools.className = 'template-section-tools';
                const controls = [['up', '↑', 'Move section up'], ['down', '↓', 'Move section down'], ['copy', '⧉', 'Duplicate section']];
                controls.forEach(([action, icon, label]) => {
                    const button = document.createElement('button');
                    button.type = 'button';
                    button.dataset.sectionAction = action;
                    button.setAttribute('aria-label', t(label));
                    button.title = t(label);
                    button.textContent = icon;
                    tools.append(button);
                });
                const handle = document.createElement('span');
                handle.className = 'template-drag-handle';
                handle.draggable = true;
                handle.textContent = '⠿';
                handle.title = t('Drag to reorder');
                handle.setAttribute('aria-hidden', 'true');
                if (section.closest('.create-template-editor')) {
                    const deleteSection = section.querySelector('[data-remove-section]');
                    deleteSection.setAttribute('aria-label', t('Remove section'));
                    deleteSection.title = t('Remove section');
                    deleteSection.innerHTML = '<svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="1.8" aria-hidden="true"><path d="M4 7h16M9 7V4h6v3m3 0-1 13H7L6 7m4 3v7m4-7v7"/></svg>';
                }
                tools.prepend(handle);
                section.prepend(tools);
            };
            const updateControls = () => {
                const sections = [...sectionRoot.children];
                sections.forEach((section, index) => {
                    decorate(section);
                    section.querySelector('[data-section-action="up"]').disabled = index === 0;
                    section.querySelector('[data-section-action="down"]').disabled = index === sections.length - 1;
                    section.querySelector('[data-section-action="copy"]').disabled = sections.length >= 10;
                });
            };
            sectionRoot.addEventListener('click', event => {
                const button = event.target.closest('[data-section-action]');
                if (!button || button.disabled) return;
                const section = button.closest('[data-section-index]');
                const action = button.dataset.sectionAction;
                if (action === 'copy') {
                    const copy = section.cloneNode(true);
                    const sourceFields = section.querySelectorAll('input[name],select,textarea');
                    copy.querySelectorAll('input[name],select,textarea').forEach((input, index) => {
                        input.value = sourceFields[index].value;
                        if (input.type === 'checkbox') input.checked = sourceFields[index].checked;
                    });
                    copy.querySelectorAll('input[type="range"]').forEach(slider => slider.remove());
                    section.after(copy);
                    sectionKind(copy);
                    copy.querySelector('input[name$=".Name"]').focus();
                } else {
                    if (action === 'up') section.previousElementSibling.before(section);
                    else section.nextElementSibling.after(section);
                    updateControls();
                    const alternative = action === 'up' ? 'down' : 'up';
                    (button.disabled ? section.querySelector(`[data-section-action="${alternative}"]`) : button).focus();
                }
                reindexSections();
            });
            sectionRoot.addEventListener('dragstart', event => {
                if (!event.target.closest('.template-drag-handle')) return;
                draggedSection = event.target.closest('[data-section-index]');
                event.dataTransfer.effectAllowed = 'move';
                event.dataTransfer.setData('text/plain', draggedSection.dataset.sectionIndex);
            });
            sectionRoot.addEventListener('dragover', event => {
                if (!draggedSection || !event.target.closest('[data-section-index]')) return;
                event.preventDefault();
                event.dataTransfer.dropEffect = 'move';
            });
            sectionRoot.addEventListener('drop', event => {
                const target = event.target.closest('[data-section-index]');
                if (!draggedSection || !target) return;
                event.preventDefault();
                if (target !== draggedSection) {
                    const bounds = target.getBoundingClientRect();
                    if (event.clientY < bounds.top + bounds.height / 2) target.before(draggedSection);
                    else target.after(draggedSection);
                    reindexSections();
                }
                draggedSection = null;
            });
            sectionRoot.addEventListener('dragend', () => { draggedSection = null; });
            new MutationObserver(updateControls).observe(sectionRoot, {childList: true});
            updateControls();
        }
    }
    const templateEditor = page.querySelector('[data-template-form]');
    if (templateEditor) initializeTemplateSections(templateEditor);
    page.addEventListener('hrms:template-editor-mounted', event => initializeTemplateSections(event.target));
    function initializeAssignmentControls(root) {
        root.querySelectorAll('.appraisal-eligibility').forEach(panel=>{
            const filters=Array.from(panel.querySelectorAll('[data-eligibility-filter]'));
            const people=Array.from(panel.querySelectorAll('[data-eligibility-category]'));
            const results=panel.querySelector('.eligibility-results');
            filters.forEach(button=>button.addEventListener('click',()=>{
                const category=button.dataset.eligibilityFilter;
                let visible=0;
                people.forEach(person=>{person.hidden=category!=='all'&&person.dataset.eligibilityCategory!==category;if(!person.hidden)visible++;});
                filters.forEach(filter=>{
                    filter.setAttribute('aria-pressed',String(filter===button));
                    if(filter.dataset.eligibilityFilter==='all')filter.hidden=category==='all';
                });
                if(results)results.textContent=category==='all'?t('Showing all {0} employees needing review',visible):category==='inactive'?t('Showing {0} inactive employees',visible):t('Showing {0} employees with login unavailable',visible);
                if(category==='all')filters.find(filter=>filter.dataset.eligibilityFilter==='inactive')?.focus();
            }));
        });
        root.querySelectorAll('form').forEach(form=>{
            const hr=form.querySelector('select[name="Input.HrFinalizerId"]');if(!hr)return;
            const refresh=()=>{
                const involved=new Set(Array.from(form.querySelectorAll('input[name="Input.EmployeeIds"]:checked,select[name="Input.EmployeeId"],select[name="Input.ReviewerId"]')).map(input=>input.value).filter(Boolean));
                Array.from(hr.options).forEach(option=>{option.disabled=!!option.value&&involved.has(option.value);if(option.disabled&&option.selected)hr.value='';});
            };
            form.addEventListener('change',refresh);refresh();
        });
    }
    initializeAssignmentControls(page);
    page.addEventListener('hrms:assignment-management-ready', event => initializeAssignmentControls(event.target));
    page.addEventListener('submit',event=>{
        const form=event.target;if(event.defaultPrevented||!(form instanceof HTMLFormElement)||form.dataset.appraisalCreateForm||!form.closest('.kpi-appraisal-page'))return;
        const submitter=event.submitter;
        const message=submitter?.dataset.confirmSubmit||form.dataset.confirm;
        if(message&&!window.confirm(message)){event.preventDefault();return;}
        if(form.dataset.sending==='true'){event.preventDefault();return;}
        form.dataset.sending='true';
        // Keep the operation submitter enabled so its name/value reaches Razor Pages.
        form.setAttribute('aria-busy','true');
    });
    if(document.documentElement.dataset.appraisalPageshowBound!=='true'){
        document.documentElement.dataset.appraisalPageshowBound='true';
        window.addEventListener('pageshow',()=>document.querySelectorAll('.kpi-appraisal-page form[data-sending]').forEach(form=>{delete form.dataset.sending;form.removeAttribute('aria-busy');}));
    }
})();

// Presentation only: server-rendered values remain the source of truth.
(() => {
    'use strict';
    const clamp = value => Number.isFinite(value) ? Math.max(0, Math.min(100, value)) : 0;
    const offset = (value, radius = 69) => 2 * Math.PI * radius * (1 - clamp(value) / 100);
    const ease = t => 1 - Math.pow(1 - Math.min(1, Math.max(0, t)), 3);
    if (typeof module !== 'undefined' && module.exports) {
        module.exports.kpiMotion = { clamp, offset, ease };
    }
    if (typeof document === 'undefined') return;
    if (window.hrmsKpiMotion) { window.hrmsKpiMotion.init(); return; }
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)');
    let lastCycle = null, finishPrevious = () => {};
    const init = () => {
        const page = document.querySelector('.corporate-kpi-page:not(.site-kpi-page)');
        if (!page) { lastCycle = null; finishPrevious(); return; }
        if (page.dataset.kpiMotionReady) return;
        page.dataset.kpiMotionReady = 'true';
        finishPrevious();
        const cycle = page.querySelector('#corporate-kpi-cycle')?.value || 'all';
        const replay = cycle !== lastCycle;
        lastCycle = cycle;
        const arc = page.querySelector('.corporate-kpi-gauge-fill');
        const number = page.querySelector('[data-kpi-score-number]');
        const score = number ? Number(number.dataset.kpiScoreNumber) : null;
        const finalText = score === null ? '' : score.toFixed(2);
        const circumference = 2 * Math.PI * 69;
        if (arc) {
            arc.style.strokeDasharray = `${circumference} ${circumference}`;
            arc.style.strokeDashoffset = String(offset(score));
        }
        if (number) number.textContent = finalText;
        const bars = [...page.querySelectorAll('.corporate-kpi-track progress, .corporate-kpi-summary progress')]
            .filter(bar => !bar.closest('.corporate-kpi-drawer'));
        // Native progress pseudo-elements do not reliably transition in Chromium.
        // Keep the semantic progress element and animate an ordinary visual fill.
        const fills = bars.map(bar => {
            const track = document.createElement('span');
            track.className = 'kpi-motion-track';
            if (bar.closest('[data-missing="true"]')) track.classList.add('kpi-motion-empty');
            track.setAttribute('aria-hidden', 'true');
            const fill = document.createElement('span');
            fill.className = 'kpi-motion-fill';
            fill.style.width = `${clamp(bar.value / (bar.max || 100) * 100)}%`;
            bar.before(track); track.append(fill);
            track.style.height = `${bar.getBoundingClientRect().height || 10}px`;
            // A sibling overlay leaves the accessible progress node in place.
            bar.classList.add('kpi-motion-native');
            return fill;
        });
        let frame = 0, startFrame = 0, cancelled = false;
        const labels = [], animations = [];
        const finish = () => {
            cancelled = true;
            animations.forEach(animation => animation.cancel());
            fills.forEach(fill => { fill.style.transform = 'scaleX(1)'; });
            cancelAnimationFrame(frame); cancelAnimationFrame(startFrame);
            if (arc) { arc.style.transition = 'none'; arc.style.strokeDashoffset = String(offset(score)); }
            if (number) number.textContent = finalText;
            bars.forEach(bar => { bar.style.setProperty('--kpi-motion-scale', '1'); bar.style.setProperty('--kpi-motion-delay', '0ms'); });
            labels.forEach(label => { label.style.opacity = '1'; label.style.transition = 'none'; });
        };
        finishPrevious = finish;
        if (!replay || reduced.matches) { finish(); return; }
        if (arc && score > 0) { arc.style.transition = 'none'; arc.style.strokeDashoffset = String(circumference); }
        if (number && score > 0) number.textContent = '0.00';
        bars.forEach((bar, index) => {
            if (!(bar.value > 0)) return;
            fills[index].style.transform = 'scaleX(0)';
            bar.classList.add('kpi-motion-bar');
            bar.style.setProperty('--kpi-motion-scale', '0');
            bar.style.setProperty('--kpi-motion-delay', `${Math.min(index * 80, 400)}ms`);
            const label = bar.closest('.corporate-kpi-progress')?.querySelector('small')
                || bar.closest('.corporate-kpi-issue-progress')?.querySelector('span');
            if (label) {
                labels.push(label); label.style.opacity = '0';
                label.style.transition = `opacity 150ms ease-out ${800 + Math.min(index * 80, 400)}ms`;
            }
        });
        // Two frames ensure the empty state is painted before starting CSS transitions.
        startFrame = requestAnimationFrame(() => {
            startFrame = requestAnimationFrame(() => {
                if (cancelled || !page.isConnected) return;
                if (arc && score > 0) {
                    arc.style.transition = 'stroke-dashoffset 1000ms cubic-bezier(0.22, 1, 0.36, 1)';
                    arc.style.strokeDashoffset = String(offset(score));
                }
                bars.forEach((bar, index) => {
                    bar.style.setProperty('--kpi-motion-scale', '1');
                    fills[index].style.transform = 'scaleX(1)';
                    if (bar.value > 0) animations.push(fills[index].animate(
                        [{ transform: 'scaleX(0)' }, { transform: 'scaleX(1)' }],
                        { duration: 800, delay: Math.min(index * 80, 400),
                          easing: 'cubic-bezier(0.22, 1, 0.36, 1)', fill: 'backwards' }));
                });
                labels.forEach(label => { label.style.opacity = '1'; });
                if (!(score > 0) || !number) return;
                const started = performance.now();
                const tick = now => {
                    if (cancelled || !page.isConnected) return;
                    const t = Math.min(1, (now - started) / 1000);
                    number.textContent = t === 1 ? finalText : (score * ease(t)).toFixed(2);
                    if (t < 1) frame = requestAnimationFrame(tick);
                };
                frame = requestAnimationFrame(tick);
            });
        });
    };
    window.hrmsKpiMotion = { init };
    document.addEventListener('hrms:page-ready', init);
    reduced.addEventListener('change', () => { if (reduced.matches) finishPrevious(); });
    init();
})();
