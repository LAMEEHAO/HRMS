(() => {
    const initialize = () => {
        document.querySelectorAll('[data-next-round="true"]:not([data-interview-bound])').forEach(select=>{
            select.dataset.interviewBound='true';
            select.addEventListener('change',()=>{select.form.querySelector('[name="Schedule.RoundNo"]').value=select.selectedOptions[0]?.dataset.round||'1';});
        });
        document.querySelectorAll('[data-scorecard]:not([data-interview-bound])').forEach(form => {
            form.dataset.interviewBound = 'true';
            const update = () => {
                let sum = 0, weight = 0;
                form.querySelectorAll('[data-criterion]').forEach(item => {
                    const rating = item.querySelector('[data-rating]');
                    const omitted = item.querySelector('[data-not-assessed]')?.checked;
                    if (omitted) rating.value = '';
                    const score = Number(rating.value), w = Number(item.dataset.weight);
                    if (!omitted && score >= 1 && score <= 5 && w > 0) { sum += score * w; weight += w; }
                });
                form.querySelector('[data-score-average]').textContent = weight ? (sum / weight).toFixed(2) + ' / 5' : 'Not assessed';
            };
            form.addEventListener('change', update); update();
        });
        document.querySelectorAll('[data-template-form]:not([data-interview-bound])').forEach(form => {
            form.dataset.interviewBound = 'true';
            const container = form.querySelector('[data-template-criteria]');
            const reindex = () => container.querySelectorAll('[data-template-criterion]').forEach((item, n) => {
                item.querySelectorAll('[name]').forEach(control => control.name = control.name.replace(/Input\.Criteria\[\d+\]/, `Input.Criteria[${n}]`));
                item.querySelectorAll('[id]').forEach(control => control.id = control.id.replace(/Input_Criteria_\d+__/, `Input_Criteria_${n}__`));
                item.querySelectorAll('[data-valmsg-for]').forEach(control => control.dataset.valmsgFor = control.dataset.valmsgFor.replace(/Input\.Criteria\[\d+\]/, `Input.Criteria[${n}]`));
            });
            form.addEventListener('click', event => {
                const remove = event.target.closest('[data-remove-criterion]');
                if (remove && container.children.length > 1) { remove.closest('[data-template-criterion]').remove(); reindex(); }
                if (event.target.closest('[data-add-criterion]') && container.children.length < 20) {
                    const clone = container.firstElementChild.cloneNode(true);
                    clone.querySelectorAll('input,textarea').forEach(control => {
                        if (control.matches('[data-criterion-key]')) control.value = crypto.randomUUID().replaceAll('-', '');
                        else if (control.type === 'checkbox') control.checked = control.name.endsWith('.Required');
                        else if (control.type !== 'hidden') control.value = control.type === 'number' ? '1' : '';
                        control.classList.remove('input-validation-error'); control.removeAttribute('aria-invalid');
                    });
                    clone.querySelectorAll('[data-valmsg-for]').forEach(message => message.textContent = '');
                    container.append(clone); reindex(); clone.querySelector('input:not([type=hidden])').focus();
                }
            });
        });
        document.querySelectorAll('[data-cv-preview]:not([data-interview-bound])').forEach(details => {
            details.dataset.interviewBound = 'true';
            details.addEventListener('toggle', async () => {
                if (!details.open || details.dataset.loaded) return;
                details.dataset.loaded = 'true';
                const status = details.querySelector('[data-cv-status]'); status.textContent = 'Checking and loading document…';
                try {
                    const response = await fetch(details.dataset.cvUrl, { credentials: 'same-origin', cache: 'no-store' });
                    if (!response.ok || response.redirected) {
                        const messages = { 404:'The document file is missing.', 403:'You no longer have access to this CV.', 409:'Document integrity verification failed.', 503:'The document is quarantined or scanning is unavailable. Contact your administrator.' };
                        throw new Error(messages[response.status] || 'Document access is unavailable. Sign in again or contact your administrator.');
                    }
                    const type = response.headers.get('Content-Type')?.split(';')[0];
                    if (!['application/pdf','image/jpeg','image/png'].includes(type)) throw new Error('Preview is unavailable for this file type. Use Download CV.');
                    const url = URL.createObjectURL(await response.blob());
                    const preview = document.createElement(type === 'application/pdf' ? 'iframe' : 'img');
                    preview.src = url; preview.title = 'Candidate CV'; preview.alt = 'Candidate CV';
                    details.querySelector('[data-cv-content]').replaceChildren(preview); status.textContent = '';
                    const observer = new MutationObserver(() => { if (!details.isConnected) { URL.revokeObjectURL(url); observer.disconnect(); } });
                    observer.observe(document.body, {childList:true,subtree:true});
                } catch (error) { status.textContent = error.message; status.setAttribute('role','alert'); }
            });
        });
        const form = document.getElementById('availabilityBuilderForm');
        if (form && !form.dataset.interviewBound) {
            form.dataset.interviewBound = 'true';
            const startTimeInput = document.getElementById('availStartTime');
            const endTimeInput = document.getElementById('availEndTime');
            const previewContainer = document.getElementById('slotPreviewPills');
            
            const updatePreview = () => {
                if (!startTimeInput || !endTimeInput || !previewContainer) return;
                const startVal = startTimeInput.value;
                const endVal = endTimeInput.value;
                previewContainer.innerHTML = '';
                if (!startVal || !endVal) return;
                
                const [startH, startM] = startVal.split(':').map(Number);
                const [endH, endM] = endVal.split(':').map(Number);
                let startMinutes = startH * 60 + startM;
                const endMinutes = endH * 60 + endM;
                
                if (endMinutes <= startMinutes) {
                    previewContainer.innerHTML = '<span style="color:#b62323;">End time must be after start time</span>';
                    return;
                }
                
                let count = 0;
                while (startMinutes + 30 <= endMinutes) {
                    count++;
                    const sH = String(Math.floor(startMinutes / 60)).padStart(2, '0');
                    const sM = String(startMinutes % 60).padStart(2, '0');
                    const nextMinutes = startMinutes + 30;
                    const eH = String(Math.floor(nextMinutes / 60)).padStart(2, '0');
                    const eM = String(nextMinutes % 60).padStart(2, '0');
                    
                    const pill = document.createElement('span');
                    pill.className = 'slot-pill available';
                    pill.style.cssText = 'padding:0.25rem 0.5rem; font-size:0.8rem; background:#e6f4ea; border:1px solid #b7e1cd; color:#137333; border-radius:6px;';
                    pill.textContent = `${sH}:${sM} - ${eH}:${eM}`;
                    previewContainer.appendChild(pill);
                    startMinutes = nextMinutes;
                }
                if (count === 0) {
                    previewContainer.innerHTML = '<span style="color:#b62323;">Window must be at least 30 minutes</span>';
                }
            };
            
            startTimeInput?.addEventListener('input', updatePreview);
            endTimeInput?.addEventListener('input', updatePreview);
            updatePreview();
        }
        const summary = document.querySelector('.interview-validation.validation-summary-errors');
        if (summary) {
            document.querySelectorAll('.interview-page .input-validation-error').forEach(field => field.setAttribute('aria-invalid','true'));
            summary.focus({preventScroll:true});
        }
    };
    if (!window.__hrmsInterviews) { window.__hrmsInterviews = true; document.addEventListener('hrms:page-ready',initialize); }
    initialize();
})();
