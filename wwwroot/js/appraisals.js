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
                `${Math.min(matches.length, showAll ? matches.length : 3)} of ${matches.length} issues shown`;
        };
        filter.addEventListener('change', () => { showAll = false; update(); });
        more.addEventListener('click', () => { showAll = true; update(); });
        update();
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
            const count = records.filter(record => !record.hidden).length;
            empty.hidden = status === 'all' || count > 0;
            announcement.textContent = `${count} KPIs shown on this page`;
        });
    }

    const statusGuide = page.querySelector('#corporate-kpi-status-guide');
    const statusGuideButton = page.querySelector('[popovertarget="corporate-kpi-status-guide"]');
    if (statusGuide && statusGuideButton) {
        statusGuide.addEventListener('toggle', event => {
            if (event.newState === 'closed') statusGuideButton.focus({ preventScroll: true });
        });
    }

    const kpiSearch = page.querySelector('#corporate-kpi-search');
    const clearKpiSearch = page.querySelector('[data-kpi-clear-search]');
    if (kpiSearch && clearKpiSearch) {
        const sync = () => { clearKpiSearch.hidden = !kpiSearch.value; };
        kpiSearch.addEventListener('input', sync);
        clearKpiSearch.addEventListener('click', () => {
            kpiSearch.value = '';
            sync();
            kpiSearch.focus();
        });
        sync();
    }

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
        drawer.showModal();
        drawer.querySelector('h2')?.focus();
        if (restoreLinkFocus) drawer.addEventListener('close', () => link.focus({ preventScroll: true }), { once: true });
    });

    page.querySelectorAll('[data-cycle-shift]').forEach(panel => {
        const slider = panel.querySelector('input');
        const output = panel.querySelector('output');
        const link = panel.querySelector('a');
        const editorUrl = link.href;
        const refresh = () => {
            const days = Number(slider.value);
            const label = days === 0 ? 'No change' : `${Math.abs(days)} day${Math.abs(days) === 1 ? '' : 's'} ${days < 0 ? 'earlier' : 'later'}`;
            slider.setAttribute('aria-valuetext', label);
            output.textContent = label;
            link.href = days === 0 ? editorUrl : `${editorUrl}#shift-cycle-${panel.dataset.cycleShift}-${days}`;
        };
        slider.addEventListener('input', refresh);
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
                notice.textContent = 'Proposed dates are shown below. Review them and save the cycle to apply the change.';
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

    const sectionRoot=page.querySelector('[data-sections]');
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
        const button=document.createElement('button');button.type='button';button.className='dashboard-button company-cancel-button appraisal-remove';button.dataset[kind==='section'?'removeSection':'removeCriterion']='';button.textContent=kind==='section'?'Remove section':'Remove criterion';return button;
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
    page.querySelector('[data-add-section]')?.addEventListener('click',()=>{
        if(!sectionRoot||sectionRoot.children.length>=10)return;
        const n=sectionRoot.children.length;
        const section=document.createElement('section');section.className='appraisal-section-editor';section.dataset.sectionIndex=String(n);
        const grid=document.createElement('div');grid.className='appraisal-grid';
        grid.append(field('Section name',`Input.Sections[${n}].Name`));
        const label=document.createElement('label');const caption=document.createElement('span');caption.textContent='Kind';const select=document.createElement('select');select.name=`Input.Sections[${n}].Kind`;
        for(const [value,text] of [['KPI','KPI goals'],['RATING','Rating criteria']]){const option=document.createElement('option');option.value=value;option.textContent=text;select.append(option);}
        label.append(caption,select);grid.append(label,field('Section weight (%)',`Input.Sections[${n}].Weight`,'number'));
        const info=document.createElement('p');info.textContent='KPI sections use agreed goals. In a rating section, criterion weights must total 100%.';
        const criteria=document.createElement('div');criteria.dataset.criteria='';
        const add=document.createElement('button');add.type='button';add.className='dashboard-button company-cancel-button';add.dataset.addCriterion='';add.textContent='Add rating criterion';
        section.append(removeControl('section'),grid,info,criteria,add);sectionRoot.append(section);sectionKind(section);grid.querySelector('input')?.focus();
    });
    sectionRoot?.addEventListener('click',event=>{
        const remove=event.target.closest('[data-remove-section],[data-remove-criterion]');
        if(remove){const target=remove.closest(remove.hasAttribute('data-remove-section')?'[data-section-index]':'[data-criterion]');target?.remove();reindexSections();return;}
        const add=event.target.closest('[data-add-criterion]');if(!add)return;
        const section=add.closest('[data-section-index]');const root=section.querySelector('[data-criteria]');const n=section.dataset.sectionIndex;const k=root.children.length;if(k>=30)return;
        const card=document.createElement('div');card.className='appraisal-criterion-editor';card.dataset.criterion='';const grid=document.createElement('div');grid.className='appraisal-grid';const prefix=`Input.Sections[${n}].Criteria[${k}]`;
        grid.append(field('Criterion name',`${prefix}.Name`),field('Weight (%)',`${prefix}.Weight`,'number'),field('Minimum rating',`${prefix}.Minimum`,'number','0'),field('Maximum rating',`${prefix}.Maximum`,'number','5'));
        const required=document.createElement('label');required.className='appraisal-check';const box=document.createElement('input');box.type='checkbox';box.name=`${prefix}.IsRequired`;box.value='true';box.checked=true;
        const unchecked=document.createElement('input');unchecked.type='hidden';unchecked.name=box.name;unchecked.value='false';required.append(box,document.createTextNode('Required'));
        card.append(removeControl('criterion'),grid,field('Rating guidance',`${prefix}.Guidance`,'textarea'),field('Description',`${prefix}.Description`,'textarea'),required,unchecked);root.append(card);grid.querySelector('input')?.focus();
    });
    page.querySelectorAll('.appraisal-eligibility').forEach(panel=>{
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
            if(results)results.textContent=category==='all'?`Showing all ${visible} employees needing review`:`Showing ${visible} ${category==='inactive'?'inactive employees':'employees with login unavailable'}`;
            if(category==='all')filters.find(filter=>filter.dataset.eligibilityFilter==='inactive')?.focus();
        }));
    });
    page.querySelectorAll('form').forEach(form=>{
        const hr=form.querySelector('select[name="Input.HrFinalizerId"]');if(!hr)return;
        const refresh=()=>{
            const involved=new Set(Array.from(form.querySelectorAll('input[name="Input.EmployeeIds"]:checked,select[name="Input.EmployeeId"],select[name="Input.ReviewerId"]')).map(input=>input.value).filter(Boolean));
            Array.from(hr.options).forEach(option=>{option.disabled=!!option.value&&involved.has(option.value);if(option.disabled&&option.selected)hr.value='';});
        };
        form.addEventListener('change',refresh);refresh();
    });
    page.addEventListener('submit',event=>{
        const form=event.target;if(!(form instanceof HTMLFormElement)||!form.closest('.kpi-appraisal-page'))return;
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
