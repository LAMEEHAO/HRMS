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
        const calendarContainer = document.querySelector('.calendar-month-grid');
        if (calendarContainer && !calendarContainer.dataset.interviewBound) {
            calendarContainer.dataset.interviewBound = 'true';
            const dataScript = document.getElementById('calendarMonthData');
            let monthData = [];
            if (dataScript) {
                try { monthData = JSON.parse(dataScript.textContent || '[]'); } catch (e) { console.error('Failed to parse calendarMonthData', e); }
            }
            const dataByDate = new Map(monthData.map(d => [d.date, d]));
            const inspector = document.getElementById('calendarDayInspector');
            const titleDate = inspector?.querySelector('.inspector-date-display');
            const summaryBadge = document.getElementById('inspectorSummaryBadge');
            const slotsContainer = document.getElementById('inspectorSlotsContainer');

            const selectDay = (dateStr) => {
                const dayData = dataByDate.get(dateStr);
                if (!dayData || !inspector || !slotsContainer) return;

                calendarContainer.querySelectorAll('.calendar-day-cell').forEach(cell => {
                    const match = cell.dataset.calDate === dateStr;
                    cell.classList.toggle('is-selected', match);
                    if (match) cell.setAttribute('aria-current', 'date');
                    else cell.removeAttribute('aria-current');
                });

                if (titleDate) titleDate.textContent = dayData.dayFormatted;
                if (summaryBadge) {
                    summaryBadge.textContent = `${dayData.totalSlots} total slots (${dayData.openCount} available, ${dayData.bookedCount} booked)`;
                }

                slotsContainer.innerHTML = '';
                if (!dayData.slots || dayData.slots.length === 0) {
                    const emptyP = document.createElement('p');
                    emptyP.className = 'interview-muted';
                    emptyP.id = 'inspectorEmptyMsg';
                    emptyP.textContent = 'No availability blocks or scheduled interviews on this date. Click on another day or configure availability windows above.';
                    slotsContainer.appendChild(emptyP);
                    return;
                }

                dayData.slots.forEach(slot => {
                    if (slot.isBooked) {
                        const a = document.createElement('a');
                        a.className = 'slot-pill booked';
                        if (slot.detailUrl) a.href = slot.detailUrl;
                        a.title = 'Click to view interview details and scorecard';

                        const strong = document.createElement('strong');
                        strong.textContent = `${slot.start} – ${slot.end}`;
                        a.appendChild(strong);

                        const span = document.createElement('span');
                        span.className = 'pill-candidate';
                        span.textContent = `${slot.candidateName || 'Candidate'} (R${slot.roundNo || 1})`;
                        a.appendChild(span);

                        if (slot.vacancyTitle) {
                            const small = document.createElement('small');
                            small.className = 'pill-vacancy';
                            small.textContent = slot.vacancyTitle;
                            a.appendChild(small);
                        }
                        slotsContainer.appendChild(a);
                    } else if (slot.isPast) {
                        const div = document.createElement('div');
                        div.className = 'slot-pill past';
                        const strong = document.createElement('strong');
                        strong.textContent = `${slot.start} – ${slot.end}`;
                        div.appendChild(strong);
                        const span = document.createElement('span');
                        span.textContent = 'Past Slot';
                        div.appendChild(span);
                        slotsContainer.appendChild(div);
                    } else {
                        const div = document.createElement('div');
                        div.className = 'slot-pill available';
                        const strong = document.createElement('strong');
                        strong.textContent = `${slot.start} – ${slot.end}`;
                        div.appendChild(strong);
                        const span = document.createElement('span');
                        span.textContent = 'Available · Open';
                        div.appendChild(span);
                        slotsContainer.appendChild(div);
                    }
                });
            };

            calendarContainer.addEventListener('click', event => {
                const cell = event.target.closest('.calendar-day-cell');
                if (event.target.closest('a.calendar-slot-badge')) return;
                if (cell && cell.dataset.calDate) {
                    selectDay(cell.dataset.calDate);
                }
            });

            calendarContainer.addEventListener('keydown', event => {
                if (event.key === 'Enter' || event.key === ' ') {
                    const cell = event.target.closest('.calendar-day-cell');
                    if (cell && cell.dataset.calDate) {
                        event.preventDefault();
                        selectDay(cell.dataset.calDate);
                    }
                }
            });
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
